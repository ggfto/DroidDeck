import 'dart:async';
import 'dart:convert';
import 'dart:math' as math;

import 'package:droiddeck/core/core.dart';
import 'package:droiddeck/src/services/signalr_service.dart';
import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';

/// Tipos de botão de informação (dynamicType) desenhados por [InfoDeckButton].
const infoTypes = {
  'clock',
  'time_progress',
  'weather',
  'forecast',
  'world_clock',
  'sun_moon',
  'rss_feed',
  'top_processes',
  'photo_frame',
  'webcam',
  'now_playing',
  'command',
  'url',
  'notifications',
  'ai_usage',
  'ai_sessions',
  'website_status',
  'calendar',
  'month_calendar',
  'device_calendar',
  'notes',
  'checklist',
};

/// Botão que mostra uma informação ao vivo: relógio, clima, o que está tocando, a saída
/// de um comando ou um valor de uma URL. O relógio é calculado aqui; o resto vem do PC
/// (ReceiveInfoState / ReceiveNowPlaying). O toque executa a ação do botão, se houver —
/// exceto no "tocando agora", que alterna play/pause quando não há outra ação de mídia no toque.
class InfoDeckButton extends StatefulWidget {
  final DeckButton button;
  final VoidCallback onTap;
  final VoidCallback onLongPress;
  final Color? color;

  const InfoDeckButton({
    super.key,
    required this.button,
    required this.onTap,
    required this.onLongPress,
    this.color,
  });

  @override
  State<InfoDeckButton> createState() => _InfoDeckButtonState();
}

class _InfoDeckButtonState extends State<InfoDeckButton> {
  Timer? _tick;
  Timer? _deviceTimer;
  List<Map<String, dynamic>> _deviceRows = const [];
  String? _deviceError;
  bool _deviceLoading = true;

  String get _type => widget.button.dynamicType ?? '';
  Map<String, String> get _params => widget.button.dynamicParameters ?? const {};

  /// Tocando agora: o toque alterna play/pause em vez de cair na ação (pause/play) do botão.
  /// No preview do configurador não: lá o toque é só pra arrastar o botão de lugar.
  bool get _toggleOnTap =>
      !WebMode.configurator &&
      nowPlayingTapToggles(_type, widget.button.action?.type,
          widget.button.action?.parameters['command'], _params);

  Future<void> _toggleMedia() async {
    try {
      await Injector.get<DroidDeckClient>().postJson('/api/v1/Media/command', {'command': 'playpause'});
    } catch (_) {}
  }

  @override
  void initState() {
    super.initState();
    // Relógio precisa redesenhar a cada segundo (ponteiros e segundos); o
    // calendário do mês só muda na virada do dia, então acorda devagar.
    final every = switch (_type) {
      'clock' => const Duration(seconds: 1),
      'month_calendar' || 'time_progress' => const Duration(seconds: 30),
      _ => null,
    };
    if (every != null) {
      _tick = Timer.periodic(every, (_) {
        if (mounted) setState(() {});
      });
    }
    if (_type == 'device_calendar') {
      _loadDeviceEvents();
      _deviceTimer = Timer.periodic(const Duration(minutes: 5), (_) => _loadDeviceEvents());
    }
  }

  @override
  void dispose() {
    _tick?.cancel();
    _deviceTimer?.cancel();
    super.dispose();
  }

  static const _deviceCalendarChannel = MethodChannel('droiddeck/device_calendar');

  /// Próximos eventos das agendas sincronizadas neste celular (Android), no mesmo
  /// formato das linhas da agenda do PC — o desenho é o mesmo dos dois.
  Future<void> _loadDeviceEvents() async {
    if (kIsWeb) {
      if (mounted) {
        setState(() {
          _deviceLoading = false;
          _deviceError = tr('Calendário indisponível');
        });
      }
      return;
    }
    try {
      final raw = await _deviceCalendarChannel
          .invokeListMethod<dynamic>('upcomingEvents', {'daysAhead': 92});
      if (!mounted) return;
      final rows = <Map<String, dynamic>>[];
      for (final e in raw ?? const []) {
        if (e is! Map) continue;
        final title = '${e['title'] ?? ''}'.trim();
        final begin = (e['begin'] as num?)?.toInt();
        if (title.isEmpty || begin == null) continue;
        rows.add({
          'text': title,
          'resetsAt': DateTime.fromMillisecondsSinceEpoch(begin).toIso8601String(),
        });
      }
      setState(() {
        _deviceRows = rows;
        _deviceError = null;
        _deviceLoading = false;
      });
    } on PlatformException catch (e) {
      if (!mounted) return;
      setState(() {
        _deviceRows = const [];
        _deviceLoading = false;
        _deviceError = e.code == 'denied' ? tr('Sem acesso ao calendário') : tr('Calendário indisponível');
      });
    } catch (_) {
      if (!mounted) return;
      setState(() {
        _deviceRows = const [];
        _deviceLoading = false;
        _deviceError = tr('Calendário indisponível');
      });
    }
  }

  @override
  Widget build(BuildContext context) {
    return DeckTile(
      color: widget.color,
      onTap: _toggleOnTap ? _toggleMedia : widget.onTap,
      onLongPress: widget.onLongPress,
      child: switch (_type) {
        'clock' => _buildClock(),
        'time_progress' => _buildTimeProgress(),
        'month_calendar' => _buildMonthCalendar(),
        'device_calendar' => _buildDeviceCalendar(),
        'notes' => _buildNotes(),
        'checklist' => _buildChecklist(),
        'now_playing' => Watch((_) => _buildNowPlaying(Injector.get<SignalRService>()
            .stateOf('ReceiveNowPlaying'))),
        _ => Watch((_) {
            final all = Injector.get<SignalRService>().stateOf('ReceiveInfoState');
            final v = all[widget.button.id];
            return _buildValue(v is Map ? Map<String, dynamic>.from(v) : null);
          }),
      },
    );
  }

  String? get _label =>
      (widget.button.label?.isNotEmpty ?? false) ? widget.button.label : null;

  Widget _small(String text, {double alpha = 0.7, int maxLines = 1}) => Builder(
        builder: (context) => Text(
          text,
          textAlign: TextAlign.center,
          maxLines: maxLines,
          overflow: TextOverflow.ellipsis,
          style: TextStyle(
            fontSize: 10,
            color: DeckTile.foregroundOf(context).withValues(alpha: alpha),
          ),
        ),
      );

  /// Como [_small], mas encolhe o texto em vez de cortá-lo com reticências —
  /// para texto comprido em botão de uma casa (a data por extenso, por exemplo).
  Widget _smallFit(String text, {double alpha = 0.7}) => FittedBox(
        fit: BoxFit.scaleDown,
        child: _small(text, alpha: alpha),
      );

  Widget _big(String text, {int maxLines = 1}) => FittedBox(
        fit: BoxFit.scaleDown,
        child: Text(
          text,
          textAlign: TextAlign.center,
          maxLines: maxLines,
          style: const TextStyle(fontSize: 22, fontWeight: FontWeight.bold),
        ),
      );

  // ---- Relógio ----

  Widget _buildClock() {
    final now = DateTime.now();
    final seconds = _params['showSeconds'] == 'true';
    final date =
        _params['showDate'] != 'false' ? clockDateLabel(now, _params['dateFormat']) : null;
    if (_params['style'] == 'analog') {
      return _buildAnalogClock(now, seconds: seconds, date: date);
    }
    return Padding(
      padding: const EdgeInsets.all(4),
      child: Column(
        mainAxisAlignment: MainAxisAlignment.center,
        children: [
          if (_label != null) _small(_label!),
          _big(clockTimeLabel(now, h24: _params['format24'] != 'false', seconds: seconds)),
          if (date != null) _smallFit(date),
        ],
      ),
    );
  }

  /// Relógio de ponteiros: o mostrador ocupa o espaço que sobra entre o rótulo
  /// e a data; em botão largo, quem limita é a altura.
  Widget _buildAnalogClock(DateTime now, {required bool seconds, required String? date}) {
    return Padding(
      padding: const EdgeInsets.all(4),
      child: Column(
        children: [
          if (_label != null) _small(_label!),
          Expanded(
            child: Center(
              child: AspectRatio(
                aspectRatio: 1,
                child: Semantics(
                  // O desenho não fala nada ao leitor de tela: a hora vai no rótulo dele.
                  label: clockTimeLabel(now, h24: true, seconds: seconds) +
                      (date != null ? ', $date' : ''),
                  child: Builder(builder: (context) {
                    return CustomPaint(
                      painter: _AnalogClockPainter(
                        now: now,
                        showSeconds: seconds,
                        foreground: DeckTile.foregroundOf(context),
                        accent: Theme.of(context).colorScheme.primary,
                      ),
                    );
                  }),
                ),
              ),
            ),
          ),
          if (date != null) _smallFit(date),
        ],
      ),
    );
  }

  // ---- Progresso do tempo ----

  /// Quanto do dia/semana/mês/ano já passou, em barra — calculado aqui, como o relógio.
  Widget _buildTimeProgress() {
    final now = DateTime.now();
    final period = _params['period'];
    final fraction = timeProgressFraction(now, period).clamp(0.0, 1.0);
    return Builder(builder: (context) {
      final fg = DeckTile.foregroundOf(context);
      return Padding(
        padding: const EdgeInsets.all(4),
        child: Column(
          mainAxisAlignment: MainAxisAlignment.center,
          children: [
            _small(_label ?? tr(timePeriodLabel(period))),
            const SizedBox(height: 2),
            _big('${timeProgressPercent(fraction)}%'),
            const SizedBox(height: 6),
            Padding(
              padding: const EdgeInsets.symmetric(horizontal: 6),
              child: ClipRRect(
                borderRadius: BorderRadius.circular(3),
                child: LinearProgressIndicator(
                  value: fraction,
                  minHeight: 6,
                  backgroundColor: fg.withValues(alpha: 0.12),
                  valueColor: AlwaysStoppedAnimation(Theme.of(context).colorScheme.primary),
                ),
              ),
            ),
            const SizedBox(height: 3),
            _smallFit(timeRemainingLabel(now, period), alpha: 0.65),
          ],
        ),
      );
    });
  }

  // ---- Previsão do tempo ----

  /// Sete dias (ou os que couberem): dia da semana, ícone e mínima/máxima.
  Widget _buildForecast(List<Map> rows, String? sub) {
    return LayoutBuilder(builder: (context, c) {
      final fg = DeckTile.foregroundOf(context);
      final now = DateTime.now();
      final fit = ((c.maxHeight - 30) / 25).floor().clamp(1, 7);
      final shown = rows.take(fit).toList();
      final content = Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(mainAxisAlignment: MainAxisAlignment.center, children: [
            Icon(Icons.wb_cloudy, size: 12, color: fg.withValues(alpha: 0.7)),
            const SizedBox(width: 4),
            Flexible(child: _small(_label ?? sub ?? '')),
          ]),
          const SizedBox(height: 4),
          Container(height: 1, color: fg.withValues(alpha: 0.18)),
          for (var i = 0; i < shown.length; i++) ...[
            if (i > 0) ...[
              const SizedBox(height: 3),
              Container(height: 1, color: fg.withValues(alpha: 0.15)),
              const SizedBox(height: 2),
            ],
            Builder(builder: (context) {
              final r = shown[i];
              final at = DateTime.tryParse('${r['resetsAt'] ?? ''}')?.toLocal() ?? now;
              final isToday = at.year == now.year && at.month == now.month && at.day == now.day;
              final min = (r['min'] as num?)?.round();
              final max = (r['max'] as num?)?.round();
              // Botão estreito: sem a mínima e com o dia da semana mais curto,
              // senão a linha não cabe (era overflow de 17px no 1×1).
              final narrow = c.maxWidth < 110;
              return Padding(
                padding: const EdgeInsets.symmetric(vertical: 3),
                child: Row(children: [
                  SizedBox(
                    width: narrow ? 26 : 32,
                    child: Text(tr(_weekdaysShort[at.weekday - 1]),
                        maxLines: 1,
                        style: TextStyle(
                            fontSize: 10,
                            fontWeight: isToday ? FontWeight.bold : FontWeight.w500,
                            color: fg.withValues(alpha: isToday ? 1 : 0.75))),
                  ),
                  Icon(weatherIcon((r['code'] as num?)?.toInt(), true), size: 15),
                  const Spacer(),
                  if (!narrow) ...[
                    Text(min != null ? '$min°' : '',
                        style: TextStyle(fontSize: 10.5, color: fg.withValues(alpha: 0.6))),
                    const SizedBox(width: 5),
                  ],
                  Text(max != null ? '$max°' : '',
                      style: const TextStyle(fontSize: 11, fontWeight: FontWeight.bold)),
                ]),
              );
            }),
          ],
        ],
      );
      return Padding(
        padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 6),
        child: Align(
          alignment: Alignment.center,
          child: FittedBox(
            fit: BoxFit.scaleDown,
            child: SizedBox(width: math.max(0, c.maxWidth - 16), child: content),
          ),
        ),
      );
    });
  }

  // ---- Relógio mundial, sol e lua, feed, processos e imagem ----

  /// Lista com divisórias (relógio mundial, feed, processos): o miolo comum
  /// dos três — cabeçalho, risca e uma linha por item, sem estourar a altura.
  Widget _dividedList(BuildContext context, BoxConstraints c, Widget header, List<Widget> rows,
      {required double rowHeight}) {
    final fg = DeckTile.foregroundOf(context);
    final fit = ((c.maxHeight - 30) / rowHeight).floor().clamp(1, 99);
    final shown = rows.take(fit).toList();
    final content = Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        header,
        const SizedBox(height: 4),
        Container(height: 1, color: fg.withValues(alpha: 0.18)),
        for (var i = 0; i < shown.length; i++) ...[
          if (i > 0) ...[
            const SizedBox(height: 3),
            Container(height: 1, color: fg.withValues(alpha: 0.15)),
            const SizedBox(height: 2),
          ],
          shown[i],
        ],
      ],
    );
    return Padding(
      padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 6),
      child: Align(
        alignment: Alignment.center,
        child: FittedBox(
          fit: BoxFit.scaleDown,
          child: SizedBox(width: math.max(0, c.maxWidth - 16), child: content),
        ),
      ),
    );
  }

  Widget _listHeader(Color fg, IconData icon, String text) => Row(
        mainAxisAlignment: MainAxisAlignment.center,
        children: [
          Icon(icon, size: 12, color: fg.withValues(alpha: 0.7)),
          const SizedBox(width: 4),
          Flexible(child: _small(text)),
        ],
      );

  Widget _buildWorldClock(List<Map> rows) {
    return LayoutBuilder(builder: (context, c) {
      final fg = DeckTile.foregroundOf(context);
      final now = DateTime.now();
      final today = DateTime(now.year, now.month, now.day);
      final items = [
        for (final r in rows)
          Builder(builder: (context) {
            final zone = '${r['key'] ?? ''}';
            final date = DateTime.tryParse('${r['sub'] ?? ''}');
            final diff =
                date == null ? 0 : DateTime(date.year, date.month, date.day).difference(today).inDays;
            final suffix = diff == 1 ? tr('amanhã') : (diff == -1 ? tr('ontem') : '');
            return Padding(
              padding: const EdgeInsets.symmetric(vertical: 3),
              child: Row(children: [
                Expanded(
                  child: Text(worldClockCityLabel(zone),
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: const TextStyle(fontSize: 11, fontWeight: FontWeight.w600)),
                ),
                if (suffix.isNotEmpty) ...[
                  Text(suffix, style: TextStyle(fontSize: 9, color: fg.withValues(alpha: 0.6))),
                  const SizedBox(width: 4),
                ],
                Text('${r['text'] ?? ''}',
                    style: const TextStyle(fontSize: 13, fontWeight: FontWeight.bold)),
              ]),
            );
          }),
      ];
      return _dividedList(
          context, c, _listHeader(fg, Icons.public, _label ?? tr('Relógio mundial')), items,
          rowHeight: 24);
    });
  }

  Widget _buildSunMoon(List<Map> rows, String? sub) {
    final now = DateTime.now();
    DateTime? at(String key) {
      for (final r in rows) {
        if (r['key'] == key) return DateTime.tryParse('${r['resetsAt'] ?? ''}')?.toLocal();
      }
      return null;
    }

    final sunriseRaw = at('sunrise');
    final sunsetRaw = at('sunset');
    final hasSun = sunriseRaw != null && sunsetRaw != null;
    final sunrise = sunriseRaw ?? now;
    final sunset = sunsetRaw ?? now;
    final nextIsSunrise = hasSun && now.isBefore(sunrise);
    final past = hasSun && !now.isBefore(sunset);
    final next = !hasSun ? null : (nextIsSunrise ? sunrise : (past ? sunrise : sunset));
    final caption = !hasSun
        ? ''
        : nextIsSunrise
            ? tr('O sol nasce às')
            : past
                ? tr('O sol nasceu às')
                : tr('O sol se põe às');
    String two(int n) => n.toString().padLeft(2, '0');
    final fraction = moonPhaseFraction(now);
    final illum = ((1 - math.cos(2 * math.pi * fraction)) / 2 * 100).round();
    return LayoutBuilder(builder: (context, c) {
      final fg = DeckTile.foregroundOf(context);
      final content = Column(
          mainAxisSize: MainAxisSize.min,
          mainAxisAlignment: MainAxisAlignment.center,
          children: [
            _small(_label ?? sub ?? tr('Sol e lua')),
            const SizedBox(height: 4),
            Row(mainAxisAlignment: MainAxisAlignment.center, children: [
              Column(children: [
                Icon(nextIsSunrise || past ? Icons.wb_twilight : Icons.wb_sunny, size: 24),
                Text(next != null ? '${two(next.hour)}:${two(next.minute)}' : '—',
                    style: const TextStyle(fontSize: 17, fontWeight: FontWeight.bold)),
                if (caption.isNotEmpty)
                  Text(caption, style: TextStyle(fontSize: 9.5, color: fg.withValues(alpha: 0.65))),
                if (next != null && !past)
                  Text(tr('em {dur}', {'dur': plainDuration(next.difference(now))}),
                      style: TextStyle(fontSize: 9.5, color: fg.withValues(alpha: 0.65))),
              ]),
              const SizedBox(width: 16),
              Column(children: [
                CustomPaint(
                    size: const Size.square(44),
                    painter: _MoonPainter(fraction, fg.withValues(alpha: 0.9))),
                const SizedBox(height: 2),
                Text('$illum%', style: TextStyle(fontSize: 9.5, color: fg.withValues(alpha: 0.65))),
              ]),
            ]),
          ],
        );
      // Botão baixo (1 casa de altura) não comporta sol + lua + textos: encolhe em vez de estourar.
      return Padding(
        padding: const EdgeInsets.all(4),
        child: Align(
          alignment: Alignment.center,
          child: FittedBox(
            fit: BoxFit.scaleDown,
            child: SizedBox(width: math.max(0, c.maxWidth - 8), child: content),
          ),
        ),
      );
    });
  }

  Widget _buildRss(List<Map> rows) {
    return LayoutBuilder(builder: (context, c) {
      final fg = DeckTile.foregroundOf(context);
      final items = [
        for (final r in rows)
          Padding(
            padding: const EdgeInsets.symmetric(vertical: 3),
            child: Row(children: [
              Expanded(
                child: Text('${r['text'] ?? ''}',
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: const TextStyle(fontSize: 11)),
              ),
              const SizedBox(width: 6),
              Text(relativeWhen(DateTime.tryParse('${r['resetsAt'] ?? ''}')?.toLocal()),
                  style: TextStyle(fontSize: 9, color: fg.withValues(alpha: 0.6))),
            ]),
          ),
      ];
      return _dividedList(
          context, c, _listHeader(fg, Icons.rss_feed, _label ?? tr('Feed de notícias')), items,
          rowHeight: 24);
    });
  }

  Widget _buildTopProcesses(List<Map> rows) {
    return LayoutBuilder(builder: (context, c) {
      final fg = DeckTile.foregroundOf(context);
      final items = [
        for (final r in rows)
          Padding(
            padding: const EdgeInsets.symmetric(vertical: 3),
            child: Row(children: [
              Expanded(
                child: Text('${r['text'] ?? ''}',
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: const TextStyle(fontSize: 11, fontWeight: FontWeight.w600)),
              ),
              Text('${(r['count'] as num?)?.toInt() ?? 0} MB',
                  style: TextStyle(
                      fontSize: 10.5, fontWeight: FontWeight.bold, color: fg.withValues(alpha: 0.85))),
            ]),
          ),
      ];
      return _dividedList(
          context, c, _listHeader(fg, Icons.memory, _label ?? tr('Processos do PC')), items,
          rowHeight: 22);
    });
  }

  /// Porta-retrato e webcam: a imagem que o PC manda (base64), cortada para encher o botão.
  Widget _buildImageFrame(String text, String? sub, IconData fallbackIcon) {
    var b64 = text;
    if (b64.startsWith('data:')) {
      final comma = b64.indexOf(',');
      if (comma >= 0) b64 = b64.substring(comma + 1);
    }
    Widget? image;
    if (b64.isNotEmpty) {
      try {
        image = Image.memory(base64Decode(b64),
            fit: BoxFit.cover,
            gaplessPlayback: true,
            errorBuilder: (_, __, ___) => Icon(fallbackIcon, size: 28));
      } catch (_) {}
    }
    return Padding(
      padding: const EdgeInsets.all(4),
      child: Column(children: [
        Expanded(
          child: ClipRRect(
            borderRadius: BorderRadius.circular(6),
            child: SizedBox(
              width: double.infinity,
              child: image ?? Icon(fallbackIcon, size: 28),
            ),
          ),
        ),
        if (_label != null || sub != null) ...[
          const SizedBox(height: 2),
          _small(_label ?? sub!),
        ],
      ]),
    );
  }

  // ---- Calendário do mês ----

  Widget _buildMonthCalendar() {
    final now = DateTime.now();
    final sundayFirst = _params['weekStart'] == 'sunday';
    // Com endereço ICS, o PC manda os próximos eventos e os dias ganham um
    // pontinho; sem endereço (ou antes da primeira resposta), nenhum.
    final hasUrl = _params['url']?.trim().isNotEmpty ?? false;
    return Watch((_) {
      var eventDays = const <String>{};
      if (hasUrl) {
        final v = Injector.get<SignalRService>().stateOf('ReceiveInfoState')[widget.button.id];
        final rows =
            v is Map && v['rows'] is List ? (v['rows'] as List).whereType<Map>() : const <Map>[];
        eventDays = monthEventDays(rows);
      }
      return LayoutBuilder(builder: (context, c) {
        if (!monthFitsGrid(c.maxWidth, c.maxHeight)) return _buildCalendarDay(now, eventDays);
        return _buildMonthGrid(context, now,
            sundayFirst: sundayFirst, width: c.maxWidth, height: c.maxHeight, eventDays: eventDays);
      });
    });
  }

  /// Botão pequeno deste tipo: a folha do dia de hoje, grande.
  Widget _buildCalendarDay(DateTime now, Set<String> eventDays) {
    return Padding(
      padding: const EdgeInsets.all(4),
      child: Column(
        mainAxisAlignment: MainAxisAlignment.center,
        children: [
          if (_label != null) _small(_label!),
          Flexible(
            child: FittedBox(
              fit: BoxFit.scaleDown,
              child: Text('${now.day}',
                  style: const TextStyle(fontSize: 44, fontWeight: FontWeight.bold, height: 1)),
            ),
          ),
          _smallFit(tr(_weekdayFull[now.weekday - 1])),
          _smallFit(monthYearLabel(now), alpha: 0.6),
          if (eventDays.contains(dayKey(now))) ...[
            const SizedBox(height: 3),
            Builder(
              builder: (context) => Container(
                width: 5,
                height: 5,
                decoration: BoxDecoration(
                    shape: BoxShape.circle, color: Theme.of(context).colorScheme.primary),
              ),
            ),
          ],
        ],
      ),
    );
  }

  /// Grade do mês: só as semanas de que o mês precisa (4 a 6), para não
  /// deixar uma fileira vazia embaixo num mês curto.
  Widget _buildMonthGrid(BuildContext context, DateTime now,
      {required bool sundayFirst,
      required double width,
      required double height,
      required Set<String> eventDays}) {
    final fg = DeckTile.foregroundOf(context);
    final scheme = Theme.of(context).colorScheme;
    final days = monthGridDays(now.year, now.month, sundayFirst: sundayFirst);
    final showOther = _params['showOtherMonths'] != 'false';
    final firstWeekday = sundayFirst ? DateTime.sunday : DateTime.monday;
    final firstOfMonth = days.indexWhere((d) => d.month == now.month && d.day == 1);
    final daysInMonth = DateTime(now.year, now.month + 1, 0).day;
    final rows = ((firstOfMonth + daysInMonth) / 7).ceil();
    // A bolinha do dia cabe na menor das duas medidas da casa; o número a acompanha.
    final cell = math.min(width / 7 - 2, (height - 54) / rows).clamp(16.0, 56.0);
    final fontSize = (cell * 0.45).clamp(9.0, 15.0);
    final content = Padding(
      padding: const EdgeInsets.fromLTRB(6, 4, 6, 6),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(children: [
            Expanded(
              child: Text(_label ?? monthYearLabel(now),
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: const TextStyle(fontSize: 12, fontWeight: FontWeight.bold)),
            ),
            if (_label != null) _small(monthYearLabel(now), alpha: 0.6),
          ]),
          const SizedBox(height: 2),
          Row(children: [
            for (var i = 0; i < 7; i++)
              Expanded(
                child: Text(
                    tr(_weekdaysShort[(firstWeekday - 1 + i) % 7]),
                    textAlign: TextAlign.center,
                    style: TextStyle(
                        fontSize: 9,
                        fontWeight: FontWeight.w600,
                        color: fg.withValues(alpha: 0.55))),
              ),
          ]),
          const SizedBox(height: 2),
          for (var week = 0; week < rows; week++)
            Expanded(
              child: Row(children: [
                for (final d in days.sublist(week * 7, week * 7 + 7))
                  _monthCell(d, now, fg, scheme, showOther, cell, fontSize, eventDays),
              ]),
            ),
        ],
      ),
    );
    // Grade lida número a número não diz nada útil: o rótulo resume o dia de hoje.
    return Semantics(
      label: '${monthYearLabel(now)}: ${clockDateLabel(now, 'long')}',
      child: ExcludeSemantics(child: content),
    );
  }

  Widget _monthCell(DateTime d, DateTime now, Color fg, ColorScheme scheme, bool showOther,
      double cell, double fontSize, Set<String> eventDays) {
    final inMonth = d.month == now.month;
    if (!inMonth && !showOther) {
      return const Expanded(child: SizedBox());
    }
    final isToday = d.year == now.year && d.month == now.month && d.day == now.day;
    final hasEvent = eventDays.contains(dayKey(d));
    return Expanded(
      // O pontinho fica no canto da casa (fora do círculo e longe do número),
      // não em cima do texto do dia.
      child: Stack(alignment: Alignment.center, children: [
        Center(
          child: Container(
            width: cell,
            height: cell,
            alignment: Alignment.center,
            decoration: BoxDecoration(
              shape: BoxShape.circle,
              color: isToday ? scheme.primary : null,
            ),
            child: Text('${d.day}',
                style: TextStyle(
                    fontSize: fontSize,
                    fontWeight: isToday ? FontWeight.bold : FontWeight.w500,
                    color: isToday
                        ? scheme.onPrimary
                        : fg.withValues(alpha: inMonth ? 0.92 : 0.4))),
          ),
        ),
        if (hasEvent)
          Positioned(
            top: 1.5,
            right: 1.5,
            child: Container(
              width: 4,
              height: 4,
              decoration: BoxDecoration(
                shape: BoxShape.circle,
                color: scheme.primary.withValues(alpha: inMonth ? 1 : 0.55),
              ),
            ),
          ),
      ]),
    );
  }

  // ---- Clima, comando e URL ----

  Widget _buildValue(Map<String, dynamic>? v) {
    if (v == null) {
      return Column(
        mainAxisAlignment: MainAxisAlignment.center,
        children: [
          const SizedBox(
              width: 18, height: 18, child: CircularProgressIndicator(strokeWidth: 2)),
          if (_label != null) ...[const SizedBox(height: 6), _small(_label!)],
        ],
      );
    }
    final text = '${v['text'] ?? ''}';
    final sub = v['sub'] as String?;
    final error = v['error'] == true;
    if (_type == 'weather' && !error) {
      return Column(
        mainAxisAlignment: MainAxisAlignment.center,
        children: [
          Icon(weatherIcon(v['code'] as int?, v['isDay'] != false), size: 26),
          _big(text),
          _small(_label ?? sub ?? ''),
        ],
      );
    }
    if (_type == 'forecast' && !error && v['rows'] is List) {
      return _buildForecast((v['rows'] as List).whereType<Map>().toList(), sub);
    }
    if (_type == 'world_clock' && !error && v['rows'] is List) {
      return _buildWorldClock((v['rows'] as List).whereType<Map>().toList());
    }
    if (_type == 'sun_moon' && !error && v['rows'] is List) {
      return _buildSunMoon((v['rows'] as List).whereType<Map>().toList(), sub);
    }
    if (_type == 'rss_feed' && !error && v['rows'] is List) {
      return _buildRss((v['rows'] as List).whereType<Map>().toList());
    }
    if (_type == 'top_processes' && !error && v['rows'] is List) {
      return _buildTopProcesses((v['rows'] as List).whereType<Map>().toList());
    }
    if ((_type == 'photo_frame' || _type == 'webcam') && !error) {
      return _buildImageFrame(text, sub, _type == 'photo_frame' ? Icons.photo_outlined : Icons.videocam_outlined);
    }
    if (_type == 'ai_usage' && !error && v['sections'] is List) {
      return _buildAiUsageSections((v['sections'] as List).whereType<Map>().toList());
    }
    if (_type == 'ai_usage' && !error && v['rows'] is List) {
      return _buildAiUsage((v['rows'] as List).whereType<Map>().toList());
    }
    if (_type == 'ai_sessions' && !error && v['rows'] is List) {
      return _buildAiSessions((v['rows'] as List).whereType<Map>().toList());
    }
    if (_type == 'website_status' && !error && v['rows'] is List) {
      return _buildWebsiteStatus((v['rows'] as List).whereType<Map>().toList());
    }
    if (_type == 'calendar' && !error && v['rows'] is List) {
      return _buildCalendar((v['rows'] as List).whereType<Map>().toList());
    }
    if (_type == 'notifications' && !error) {
      final count = int.tryParse(text) ?? 0;
      return Column(
        mainAxisAlignment: MainAxisAlignment.center,
        children: [
          Badge(
            isLabelVisible: count > 0,
            label: Text(count > 99 ? '99+' : '$count'),
            child: Icon(
                count > 0 ? Icons.notifications_active : Icons.notifications_none,
                size: 28),
          ),
          const SizedBox(height: 4),
          _small(_label ?? sub ?? tr('Notificações')),
        ],
      );
    }
    return Padding(
      padding: const EdgeInsets.all(4),
      child: Column(
        mainAxisAlignment: MainAxisAlignment.center,
        children: [
          if (_label != null) _small(_label!),
          if (error) ...[
            const Icon(Icons.error_outline, size: 22, color: Colors.amber),
            if (sub != null) Flexible(child: _small(sub, maxLines: 3)),
          ] else
            Flexible(
              child: text.length <= 8
                  ? _big(text)
                  : Text(
                      text,
                      textAlign: TextAlign.center,
                      maxLines: 3,
                      overflow: TextOverflow.ellipsis,
                      style: const TextStyle(fontSize: 12, fontWeight: FontWeight.w600),
                    ),
            ),
        ],
      ),
    );
  }

  // ---- Uso de IA ----

  /// Vários provedores empilhados: uma seção por ferramenta, no modo dela (tokens ou barras).
  /// O que não cabe na altura do botão fica de fora (a primeira sempre aparece).
  Widget _buildAiUsageSections(List<Map> sections) {
    return Padding(
      padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 2),
      child: LayoutBuilder(builder: (context, c) {
        final fg = DeckTile.foregroundOf(context);
        double heightOf(Map s) {
          final rows = (s['rows'] as List?)?.length ?? 0;
          return s['mode'] == 'tokens' ? 40 : 18 + rows * 21;
        }

        final shown = <Map>[];
        var used = 0.0;
        for (final s in sections) {
          final h = heightOf(s);
          if (shown.isNotEmpty && used + h > c.maxHeight - 4) break;
          shown.add(s);
          used += h;
        }

        int countOf(Map s, String key) =>
            (((s['rows'] as List?) ?? const []).whereType<Map>().firstWhere(
                    (r) => r['key'] == key, orElse: () => const {})['count'] as num?)
                ?.toInt() ??
            0;

        Widget section(Map s) {
          final name = aiProviderName('${s['provider'] ?? ''}');
          final error = s['error'] as String?;
          final rows = ((s['rows'] as List?) ?? const []).whereType<Map>().toList();
          String rowName(String key) => switch (key) {
                'session' => tr('5 horas'),
                'agy_gemini_session' => tr('Gemini · 5h'),
                'agy_gemini_week' => tr('Gemini · Semana'),
                'agy_3p_session' => tr('Claude/GPT · 5h'),
                'agy_3p_week' => tr('Claude/GPT · Semana'),
                'budget' => tr('Orçamento'),
                'usage' => tr('Uso'),
                'month_tokens' => tr('Tokens no mês'),
                'month_requests' => tr('Requisições no mês'),
                _ => tr('Semana'),
              };
          Widget planRow(Map r) {
            final pctRaw = (r['percent'] as num?)?.toDouble();
            final count = (r['count'] as num?)?.toInt();
            final valueText = r['text'] as String?;
            return Padding(
              padding: const EdgeInsets.only(top: 2),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                mainAxisSize: MainAxisSize.min,
                children: [
                  Row(children: [
                    Expanded(
                      child: Text(rowName('${r['key'] ?? ''}'),
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: TextStyle(fontSize: 10, color: fg.withValues(alpha: 0.75))),
                    ),
                    Text(valueText ?? (pctRaw != null ? '${pctRaw.round()}%' : compactCount(count ?? 0)),
                        style: const TextStyle(fontSize: 11, fontWeight: FontWeight.bold)),
                  ]),
                  if (pctRaw != null) ...[
                    const SizedBox(height: 2),
                    ClipRRect(
                      borderRadius: BorderRadius.circular(3),
                      child: LinearProgressIndicator(
                        value: (pctRaw / 100).clamp(0.0, 1.0),
                        minHeight: 4,
                        backgroundColor: fg.withValues(alpha: 0.12),
                        valueColor: AlwaysStoppedAnimation(usageColor(pctRaw)),
                      ),
                    ),
                  ],
                ],
              ),
            );
          }

          return Padding(
            padding: const EdgeInsets.symmetric(vertical: 2),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              mainAxisSize: MainAxisSize.min,
              children: [
                Row(children: [
                  Expanded(
                    child: Text(name,
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: TextStyle(fontSize: 11, fontWeight: FontWeight.w600, color: fg)),
                  ),
                  if (error == null && s['mode'] == 'tokens')
                    Text(
                        compactCount(s['provider'] == 'freellmapi'
                            ? countOf(s, 'month_tokens')
                            : countOf(s, 'today')),
                        style: const TextStyle(fontSize: 12, fontWeight: FontWeight.bold)),
                ]),
                if (error != null)
                  Text(error,
                      maxLines: 2,
                      overflow: TextOverflow.ellipsis,
                      style: const TextStyle(fontSize: 10, color: Colors.amber))
                else if (s['mode'] == 'tokens')
                  Text(
                      s['provider'] == 'freellmapi'
                          ? tr('{n} requisições no mês', {'n': compactCount(countOf(s, 'month_requests'))})
                          : tr('7 dias: {n}', {'n': compactCount(countOf(s, 'week_tokens'))}),
                      maxLines: 1,
                      style: TextStyle(fontSize: 10, color: fg.withValues(alpha: 0.75)))
                else
                  for (final r in rows) planRow(r),
              ],
            ),
          );
        }

        return Align(
          alignment: Alignment.topCenter,
          child: FittedBox(
            fit: BoxFit.scaleDown,
            child: SizedBox(
              width: c.maxWidth,
              child: Column(
                mainAxisSize: MainAxisSize.min,
                children: [for (final s in shown) section(s)],
              ),
            ),
          ),
        );
      }),
    );
  }

  /// Limites do plano (uma barra por janela, com a hora em que zera se couber) ou tokens de
  /// hoje e da semana. As linhas vêm do PC com chave e número; nome e formato são daqui.
  Widget _buildAiUsage(List<Map> rows) {
    final provider = aiProviderName(_params['provider']);
    final title = _label ?? provider;
    // OpenCode é sempre tokens (não tem janela de plano), mesmo em perfil antigo com show=plan.
    if (_params['show'] == 'tokens' || _params['provider'] == 'opencode') {
      int count(String key) =>
          (rows.firstWhere((r) => r['key'] == key, orElse: () => const {})['count'] as num?)
              ?.toInt() ??
          0;
      // FreeLLMAPI: acumulado do mês (tokens e requisições), não hoje/semana.
      if (_params['provider'] == 'freellmapi') {
        return Padding(
          padding: const EdgeInsets.all(4),
          child: Column(
            mainAxisAlignment: MainAxisAlignment.center,
            children: [
              _small(title),
              _big(compactCount(count('month_tokens'))),
              _small(tr('no mês')),
              const SizedBox(height: 2),
              _small(tr('{n} requisições no mês', {'n': compactCount(count('month_requests'))}), alpha: 0.85),
            ],
          ),
        );
      }
      return Padding(
        padding: const EdgeInsets.all(4),
        child: Column(
          mainAxisAlignment: MainAxisAlignment.center,
          children: [
            _small(title),
            _big(compactCount(count('today'))),
            _small(tr('hoje')),
            const SizedBox(height: 2),
            _small(tr('7 dias: {n}', {'n': compactCount(count('week_tokens'))}), alpha: 0.85),
          ],
        ),
      );
    }
    return LayoutBuilder(builder: (context, c) {
      final roomy = c.maxHeight >= (rows.length > 2 ? 220 : 120);
      final fg = DeckTile.foregroundOf(context);
      Widget row(Map r) {
        final pctRaw = (r['percent'] as num?)?.toDouble();
        final pct = pctRaw ?? 0;
        final count = (r['count'] as num?)?.toInt();
        final valueText = r['text'] as String?;
        final resets = DateTime.tryParse('${r['resetsAt'] ?? ''}')?.toLocal();
        final name = switch (r['key']) {
          'session' => tr('5 horas'),
          'agy_gemini_session' => tr('Gemini · 5h'),
          'agy_gemini_week' => tr('Gemini · Semana'),
          'agy_3p_session' => tr('Claude/GPT · 5h'),
          'agy_3p_week' => tr('Claude/GPT · Semana'),
          'budget' => tr('Orçamento'),
          'usage' => tr('Uso'),
          'month_tokens' => tr('Tokens no mês'),
          'month_requests' => tr('Requisições no mês'),
          _ => tr('Semana'),
        };
        // Semana: compara com o ritmo que fecharia a semana em 100%.
        final isWeek = r['key'] == 'week' ||
            r['key'] == 'agy_gemini_week' ||
            r['key'] == 'agy_3p_week';
        final pace = isWeek && resets != null ? WeekPace.of(pct, resets) : null;
        final paceColor = switch (pace?.status) {
          PaceStatus.high => Colors.orangeAccent,
          PaceStatus.low => Colors.lightBlueAccent,
          _ => Colors.greenAccent,
        };
        return Padding(
          padding: const EdgeInsets.symmetric(vertical: 2),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            mainAxisSize: MainAxisSize.min,
            children: [
              Row(children: [
                Expanded(
                  child: Text(name,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: TextStyle(fontSize: 10, color: fg.withValues(alpha: 0.75))),
                ),
                // Fora do ritmo, o número ganha a cor: laranja gastando rápido, azul sobrando.
                // Sem porcentagem (orçamento ou mês sem teto), vale o texto ou a contagem.
                Text(valueText ?? (pctRaw != null ? '${pct.round()}%' : compactCount(count ?? 0)),
                    style: TextStyle(
                        fontSize: 12,
                        fontWeight: FontWeight.bold,
                        color: pace == null || pace.status == PaceStatus.onTrack ? null : paceColor)),
              ]),
              if (pctRaw != null) ...[
                const SizedBox(height: 2),
                LayoutBuilder(builder: (context, bar) {
                return Stack(clipBehavior: Clip.none, children: [
                  ClipRRect(
                    borderRadius: BorderRadius.circular(3),
                    child: LinearProgressIndicator(
                      value: (pct / 100).clamp(0.0, 1.0),
                      minHeight: 5,
                      backgroundColor: fg.withValues(alpha: 0.12),
                      valueColor: AlwaysStoppedAnimation(usageColor(pct)),
                    ),
                  ),
                  // Marca onde o uso "deveria" estar agora para fechar a semana em 100%.
                  if (pace != null)
                    Positioned(
                      left: (bar.maxWidth * pace.expected / 100 - 1).clamp(0.0, bar.maxWidth - 2),
                      top: -2,
                      bottom: -2,
                      child: Container(width: 2, color: fg.withValues(alpha: 0.85)),
                    ),
                  ]);
                }),
              ],
              if (roomy && pace != null)
                Padding(
                  padding: const EdgeInsets.only(top: 2),
                  child: Builder(
                    builder: (context) => FittedBox(
                      fit: BoxFit.scaleDown,
                      child: Text(pace.label,
                          maxLines: 1, style: TextStyle(fontSize: 10, color: paceColor)),
                    ),
                  ),
                ),
              if (roomy && resets != null)
                Padding(
                  padding: const EdgeInsets.only(top: 1),
                  child: _small(tr('zera {quando}', {'quando': resetLabel(resets)}), alpha: 0.6),
                ),
              if (roomy && pctRaw != null)
                Padding(
                  padding: const EdgeInsets.only(top: 1),
                  child: _small(tr('{n}% livres', {'n': '${freePercent(pct)}'}), alpha: 0.6),
                ),
            ],
          ),
        );
      }

      final content = Column(
        mainAxisSize: MainAxisSize.min,
        mainAxisAlignment: MainAxisAlignment.center,
        children: [
          Row(mainAxisAlignment: MainAxisAlignment.center, children: [
            const Icon(Icons.auto_awesome, size: 12),
            const SizedBox(width: 4),
            Flexible(child: _small(title, alpha: 0.85)),
          ]),
          const SizedBox(height: 2),
          if (rows.isEmpty) _small(tr('Sem dados'))
          else
            for (final r in rows) row(r),
        ],
      );
      return Padding(
        padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 4),
        child: Align(
          alignment: Alignment.center,
          child: FittedBox(
            fit: BoxFit.scaleDown,
            child: SizedBox(width: math.max(0, c.maxWidth - 16), child: content),
          ),
        ),
      );
    });
  }

  // ---- Sessões de IA, site, calendário, notas e checklist ----

  Widget _buildAiSessions(List<Map> rows) {
    if (rows.isEmpty) {
      return Column(mainAxisAlignment: MainAxisAlignment.center, children: [
        const Icon(Icons.auto_awesome, size: 22),
        const SizedBox(height: 4),
        _small(_label ?? tr('Sem sessões recentes')),
      ]);
    }
    final filter = _params['provider'] ?? '';
    final waiting = Injector.get<SignalRService>()
        .aiPermissions
        .value
        .where((p) => filter.isEmpty || p['provider'] == filter)
        .length;
    return Padding(
      padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 4),
      child: LayoutBuilder(builder: (context, c) {
        final fg = DeckTile.foregroundOf(context);
        Widget sessionRow(Map r) {
          final provider = '${r['key'] ?? ''}';
          final color = aiProviderColor(provider);
          final parts = <String>[
            if (filter.isEmpty) aiProviderName(provider),
            if (r['sub'] != null) '${r['sub']}',
            if (r['active'] == true) tr('ativa'),
          ];
          return Padding(
            padding: const EdgeInsets.only(top: 4),
            child: Row(
              children: [
                Container(
                  width: 28,
                  height: 28,
                  decoration: BoxDecoration(
                    color: color.withValues(alpha: 0.9),
                    borderRadius: BorderRadius.circular(8),
                  ),
                  child: Stack(children: [
                    Center(child: Icon(aiProviderIcon(provider), size: 16, color: Colors.white)),
                    if (r['active'] == true)
                      Positioned(
                        right: 2,
                        top: 2,
                        child: Container(
                          width: 7,
                          height: 7,
                          decoration: const BoxDecoration(
                              shape: BoxShape.circle, color: Colors.greenAccent),
                        ),
                      ),
                  ]),
                ),
                const SizedBox(width: 7),
                Expanded(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      Text('${r['text'] ?? ''}',
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: const TextStyle(fontSize: 12, fontWeight: FontWeight.w600)),
                      if (parts.isNotEmpty)
                        Text(parts.join(' · '),
                            maxLines: 1,
                            overflow: TextOverflow.ellipsis,
                            style:
                                TextStyle(fontSize: 9.5, color: fg.withValues(alpha: 0.65))),
                    ],
                  ),
                ),
                const SizedBox(width: 6),
                Column(
                  crossAxisAlignment: CrossAxisAlignment.end,
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    Text(compactCount((r['count'] as num?)?.toInt() ?? 0),
                        style: const TextStyle(fontSize: 13, fontWeight: FontWeight.bold)),
                    Text(relativeWhen(DateTime.tryParse('${r['resetsAt'] ?? ''}')),
                        style: TextStyle(fontSize: 9.5, color: fg.withValues(alpha: 0.65))),
                  ],
                ),
              ],
            ),
          );
        }

        return FittedBox(
          fit: BoxFit.scaleDown,
          child: SizedBox(
            width: c.maxWidth,
            child: Column(
              mainAxisAlignment: MainAxisAlignment.center,
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Row(
                  children: [
                    Expanded(child: _small(_label ?? tr('Sessões de IA'))),
                    if (waiting > 0)
                      Container(
                        padding: const EdgeInsets.symmetric(horizontal: 5, vertical: 1),
                        decoration: const BoxDecoration(
                            shape: BoxShape.circle, color: Colors.redAccent),
                        child: Text('$waiting',
                            style: const TextStyle(
                                fontSize: 10, fontWeight: FontWeight.bold, color: Colors.white)),
                      ),
                  ],
                ),
                for (final r in rows.take(3)) sessionRow(r),
              ],
            ),
          ),
        );
      }),
    );
  }

  Widget _buildWebsiteStatus(List<Map> rows) {
    final r = rows.isEmpty ? null : rows.first;
    final up = r != null && r['percent'] == 100;
    final ms = (r?['count'] as num?)?.toInt();
    final code = r?['text'] as String?;
    return Column(
      mainAxisAlignment: MainAxisAlignment.center,
      children: [
        _small(_label ?? tr('Status do site')),
        const SizedBox(height: 4),
        Row(
          mainAxisAlignment: MainAxisAlignment.center,
          children: [
            Container(
              width: 12,
              height: 12,
              decoration: BoxDecoration(
                shape: BoxShape.circle,
                color: up ? Colors.greenAccent : Colors.redAccent,
              ),
            ),
            const SizedBox(width: 6),
            Text(up ? (ms != null ? '$ms ms' : 'OK') : tr('Fora do ar'),
                style: const TextStyle(fontSize: 16, fontWeight: FontWeight.bold)),
          ],
        ),
        if (code != null && code.isNotEmpty) _small('HTTP $code', alpha: 0.6),
      ],
    );
  }

  /// Calendário do celular: mesmos blocos da agenda do ICS, mas as linhas
  /// vêm deste aparelho (ver _loadDeviceEvents), sem passar pelo PC.
  Widget _buildDeviceCalendar() {
    if (_deviceLoading) {
      return Column(
        mainAxisAlignment: MainAxisAlignment.center,
        children: [
          const SizedBox(
              width: 18, height: 18, child: CircularProgressIndicator(strokeWidth: 2)),
          if (_label != null) ...[const SizedBox(height: 6), _small(_label!)],
        ],
      );
    }
    if (_deviceError != null) {
      return Padding(
        padding: const EdgeInsets.all(4),
        child: Column(
          mainAxisAlignment: MainAxisAlignment.center,
          children: [
            const Icon(Icons.error_outline, size: 22, color: Colors.amber),
            const SizedBox(height: 4),
            Flexible(child: _small(_deviceError!, maxLines: 3)),
          ],
        ),
      );
    }
    return _buildCalendar(_deviceRows, fallbackTitle: tr('Calendário do celular'));
  }

  /// Agenda de eventos do ICS: um bloco por evento, dividido por linhas.
  /// Três tamanhos: alto/largo ganha o bloco com o dia (número e mês) e a
  /// data por extenso; largo e baixo fica em uma linha (hora + resumo);
  /// estreito empilha o resumo sobre a data, para o resumo não virar zero.
  Widget _buildCalendar(List<Map> rows, {String? fallbackTitle}) {
    return LayoutBuilder(builder: (context, c) {
      final fg = DeckTile.foregroundOf(context);
      final roomy = calendarIsRoomy(c.maxWidth, c.maxHeight);
      final stacked = !roomy && c.maxWidth < 130;
      final shown =
          rows.take(calendarRowsFit(c.maxHeight, roomy: roomy, stacked: stacked)).toList();

      Widget divider() => Container(height: 1, color: fg.withValues(alpha: 0.18));

      Widget eventRow(Map r) {
        final at = DateTime.tryParse('${r['resetsAt'] ?? ''}')?.toLocal() ?? DateTime.now();
        final summary = '${r['text'] ?? ''}';
        if (stacked) {
          return Padding(
            padding: const EdgeInsets.symmetric(vertical: 3),
            child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
              Text(summary,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: const TextStyle(fontSize: 11, fontWeight: FontWeight.w600)),
              Text(calendarEventDateLabel(at),
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: TextStyle(fontSize: 9, color: fg.withValues(alpha: 0.65))),
            ]),
          );
        }
        if (!roomy) {
          return Padding(
            padding: const EdgeInsets.symmetric(vertical: 3),
            child: Row(children: [
              SizedBox(
                width: 50,
                child: Text(resetLabel(at),
                    maxLines: 1,
                    style: const TextStyle(fontSize: 10, fontWeight: FontWeight.w600)),
              ),
              const SizedBox(width: 6),
              Expanded(
                child: Text(summary,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: const TextStyle(fontSize: 11)),
              ),
            ]),
          );
        }
        return Padding(
          padding: const EdgeInsets.symmetric(vertical: 5),
          child: Row(children: [
            SizedBox(
              width: 36,
              child: Column(
                  mainAxisSize: MainAxisSize.min,
                  mainAxisAlignment: MainAxisAlignment.center,
                  children: [
                    Text('${at.day}',
                        style: const TextStyle(fontSize: 16, fontWeight: FontWeight.bold, height: 1)),
                    Text(monthAbbrLabel(at),
                        style: TextStyle(
                            fontSize: 9,
                            fontWeight: FontWeight.w600,
                            color: fg.withValues(alpha: 0.6))),
                  ]),
            ),
            Container(width: 1, height: 36, color: fg.withValues(alpha: 0.18)),
            const SizedBox(width: 8),
            Expanded(
              child: Column(crossAxisAlignment: CrossAxisAlignment.start, mainAxisSize: MainAxisSize.min, mainAxisAlignment: MainAxisAlignment.center, children: [
                Text(summary,
                    maxLines: 2,
                    overflow: TextOverflow.ellipsis,
                    style: const TextStyle(fontSize: 12, fontWeight: FontWeight.w600)),
                Text(calendarEventDateLabel(at),
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: TextStyle(fontSize: 9.5, color: fg.withValues(alpha: 0.65))),
              ]),
            ),
          ]),
        );
      }

      final content = Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(mainAxisAlignment: MainAxisAlignment.center, children: [
            Icon(Icons.event, size: 12, color: fg.withValues(alpha: 0.7)),
            const SizedBox(width: 4),
            Flexible(child: _small(_label ?? fallbackTitle ?? tr('Calendário'))),
          ]),
          if (shown.isEmpty) ...[
            const SizedBox(height: 4),
            _small(tr('Nada na agenda')),
          ] else ...[
            SizedBox(height: roomy ? 6 : 5),
            divider(),
            for (var i = 0; i < shown.length; i++) ...[
              if (i > 0) ...[
                SizedBox(height: roomy ? 6 : 4),
                divider(),
                SizedBox(height: roomy ? 4 : 3),
              ],
              eventRow(shown[i]),
            ],
          ],
        ],
      );
      // A conta de linhas é estimativa: se passar um pouco da altura, o
      // FittedBox encolhe tudo um tiquinho em vez de estourar o botão.
      return Padding(
        padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 6),
        child: Align(
          alignment: Alignment.center,
          child: FittedBox(
            fit: BoxFit.scaleDown,
            child: SizedBox(width: math.max(0, c.maxWidth - 16), child: content),
          ),
        ),
      );
    });
  }

  Widget _buildNotes() {
    final lines = (_params['text'] ?? '')
        .split('\n')
        .map((l) => l.trim())
        .where((l) => l.isNotEmpty)
        .toList();
    return Padding(
      padding: const EdgeInsets.all(6),
      child: Column(
        mainAxisAlignment: MainAxisAlignment.center,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          _small(_label ?? tr('Notas')),
          const SizedBox(height: 2),
          if (lines.isEmpty)
            _small(tr('Sem dados'))
          else
            for (final line in lines.take(4))
              Text(line,
                  textAlign: TextAlign.center,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: const TextStyle(fontSize: 11)),
        ],
      ),
    );
  }

  Widget _buildChecklist() {
    final items = <({bool done, String label})>[];
    for (final raw in (_params['items'] ?? '').split('\n')) {
      final line = raw.trim();
      if (line.isEmpty) continue;
      var s = line.startsWith('- ') ? line.substring(2).trim() : line;
      final done = s.startsWith('[x]') || s.startsWith('[X]');
      if (done || s.startsWith('[ ]')) s = s.substring(3).trim();
      items.add((done: done, label: s));
    }
    final open = items.where((i) => !i.done).length;
    return Padding(
      padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 4),
      child: Column(
        mainAxisAlignment: MainAxisAlignment.center,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          _small(_label ?? tr('Checklist')),
          const SizedBox(height: 2),
          if (items.isEmpty)
            _small(tr('Sem dados'))
          else ...[
            for (final item in items.take(3))
              Row(children: [
                Icon(item.done ? Icons.check_box : Icons.check_box_outline_blank,
                    size: 14, color: item.done ? Colors.greenAccent : null),
                const SizedBox(width: 6),
                Expanded(
                  child: Text(item.label,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: TextStyle(
                          fontSize: 11,
                          decoration: item.done ? TextDecoration.lineThrough : null)),
                ),
              ]),
            if (open > 0) _small(tr('{n} restantes', {'n': '$open'}), alpha: 0.6),
          ],
        ],
      ),
    );
  }

  // ---- Tocando agora ----

  Widget _buildNowPlaying(Map<String, dynamic> np) {
    final title = np['title'] as String?;
    final artist = np['artist'] as String?;
    var thumb = np['thumbnailBase64'] as String?;
    if (thumb != null && thumb.startsWith('data:')) {
      thumb = thumb.substring(thumb.indexOf(',') + 1);
    }
    if (title == null || title.isEmpty) {
      return Column(
        mainAxisAlignment: MainAxisAlignment.center,
        children: [
          const Icon(Icons.music_off, size: 28),
          const SizedBox(height: 4),
          _small(_label ?? tr('Nada tocando')),
        ],
      );
    }
    Widget? cover;
    if (thumb != null && thumb.isNotEmpty) {
      try {
        cover = Image.memory(base64Decode(thumb),
            fit: BoxFit.cover,
            gaplessPlayback: true,
            errorBuilder: (_, __, ___) => const Icon(Icons.music_note));
      } catch (_) {}
    }
    return Padding(
      padding: const EdgeInsets.all(4),
      child: Column(
        mainAxisAlignment: MainAxisAlignment.center,
        children: [
          Flexible(
            child: LayoutBuilder(builder: (context, c) {
              // Botão grande (2×1) não é quadrado: a imagem não passa da altura disponível.
        final w = c.maxWidth.isFinite ? c.maxWidth * 0.62 : 48.0;
        final side = c.maxHeight.isFinite && c.maxHeight < w ? c.maxHeight : w;
              return ClipRRect(
                borderRadius: BorderRadius.circular(6),
                child: SizedBox(
                  width: side,
                  height: side,
                  child: Stack(fit: StackFit.expand, children: [
                    cover ?? const Icon(Icons.music_note, size: 28),
                    if (np['playing'] != true)
                      Container(
                        color: Colors.black45,
                        child: const Icon(Icons.pause, color: Colors.white),
                      ),
                  ]),
                ),
              );
            }),
          ),
          const SizedBox(height: 2),
          Text(title,
              textAlign: TextAlign.center,
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: const TextStyle(fontSize: 10, fontWeight: FontWeight.w600)),
          if (artist != null && artist.isNotEmpty) _small(artist),
        ],
      ),
    );
  }
}

/// Ícone do tempo pelo código WMO do Open-Meteo.
IconData weatherIcon(int? code, bool isDay) {
  if (code == null) return Icons.thermostat;
  if (code == 0) return isDay ? Icons.wb_sunny : Icons.nightlight_round;
  if (code <= 2) return isDay ? Icons.wb_cloudy : Icons.nights_stay;
  if (code == 3) return Icons.cloud;
  if (code == 45 || code == 48) return Icons.foggy;
  if (code >= 51 && code <= 67) return Icons.grain;
  if (code >= 71 && code <= 77) return Icons.ac_unit;
  if (code >= 80 && code <= 82) return Icons.umbrella;
  if (code == 85 || code == 86) return Icons.ac_unit;
  if (code >= 95) return Icons.thunderstorm;
  return Icons.cloud;
}

/// Quanto sobra livre de uma janela: 100% menos o usado (nunca abaixo de zero — há quem passe de 100%).
int freePercent(double used) => (100 - used).round().clamp(0, 100);

/// "há 5 min" de uma sessão/atividade; sem data, texto vazio (o segmento some da linha).
String relativeWhen(DateTime? at, {DateTime? now}) {
  if (at == null) return '';
  final diff = (now ?? DateTime.now()).difference(at);
  if (diff.inMinutes < 1) return tr('agora');
  if (diff.inMinutes < 60) return tr('há {n} min', {'n': '${diff.inMinutes}'});
  if (diff.inHours < 24) return tr('há {n} h', {'n': '${diff.inHours}'});
  return tr('há {n} d', {'n': '${diff.inDays}'});
}

/// Cor da barra de uso: verde, laranja a partir de 60%, vermelho a partir de 85%.
Color usageColor(double pct) {
  if (pct > 85) return Colors.redAccent;
  if (pct > 60) return Colors.orangeAccent;
  return Colors.greenAccent;
}

/// Toque do "tocando agora" alterna play/pause quando não há outra ação disputando o toque:
/// sem ação, ou ação de mídia de play/pause (o caso de quem configurou só "pause"). Ação que
/// não é de mídia — e o opt-out do editor (tapToggle=false) — continuam valendo o toque normal.
bool nowPlayingTapToggles(
    String? dynamicType, String? actionType, String? mediaCommand, Map<String, String> params) {
  if (dynamicType != 'now_playing' || params['tapToggle'] == 'false') return false;
  if (actionType == null || actionType.isEmpty || actionType == 'none') return true;
  if (actionType != 'media') return false;
  final cmd = (mediaCommand ?? '').toLowerCase();
  return cmd.isEmpty || cmd == 'playpause' || cmd == 'toggle' || cmd == 'play' || cmd == 'pause';
}

/// Cor do selo de cada ferramenta de IA no botão de sessões.
Color aiProviderColor(String provider) => switch (provider) {
      'claude' => const Color(0xFFD97757),
      'codex' => const Color(0xFF10A37F),
      'opencode' => const Color(0xFF7C8DA6),
      'agy' => const Color(0xFF4285F4),
      _ => Colors.grey,
    };

IconData aiProviderIcon(String provider) => switch (provider) {
      'claude' => Icons.auto_awesome,
      'codex' => Icons.code,
      'opencode' => Icons.terminal,
      'agy' => Icons.rocket_launch,
      _ => Icons.smart_toy,
    };

/// Nome da ferramenta de IA no título do botão; provider desconhecido cai no Claude, o padrão.
String aiProviderName(String? provider) => switch (provider) {
      'codex' => 'Codex',
      'opencode' => 'OpenCode',
      'agy' => 'Antigravity',
      'litellm' => 'LiteLLM',
      'freellmapi' => 'FreeLLMAPI',
      _ => 'Claude',
    };

/// 1234 → "1,2 mil"; 3456789 → "3,5 mi" (inglês: "3.5M"; espanhol: "3,5 M").
String compactCount(int n) {
  // As abreviações vêm do arquivo do idioma.
  String f(double v) {
    var t = v < 10 ? v.toStringAsFixed(1) : v.toStringAsFixed(0);
    if (t.endsWith('.0')) t = t.substring(0, t.length - 2);
    return decimalText(t);
  }

  if (n >= 1000000000) return tr('{n} bi', {'n': f(n / 1e9)});
  if (n >= 1000000) return tr('{n} mi', {'n': f(n / 1e6)});
  if (n >= 1000) return tr('{n} mil', {'n': f(n / 1e3)});
  return '$n';
}

/// Quando um limite zera: só a hora se for hoje; senão o dia da semana e a hora.
String resetLabel(DateTime at, {DateTime? now}) {
  now ??= DateTime.now();
  // A Anthropic manda 20:39:59.9; mostra o minuto cheio.
  at = at.add(const Duration(seconds: 30));
  String two(int n) => n.toString().padLeft(2, '0');
  final time = '${two(at.hour)}:${two(at.minute)}';
  final sameDay = at.year == now.year && at.month == now.month && at.day == now.day;
  if (sameDay) return time;
  const days = ['seg', 'ter', 'qua', 'qui', 'sex', 'sáb', 'dom'];
  return '${tr(days[at.weekday - 1])} $time';
}

enum PaceStatus { low, onTrack, high }

/// Ritmo do uso semanal: onde o uso estaria agora num ritmo constante que fecha a semana em
/// 100% ([expected]) e onde ele fecha se continuar como está ([projected]).
class WeekPace {
  final double expected;
  final double projected;
  final PaceStatus status;

  const WeekPace(this.expected, this.projected, this.status);

  static const week = Duration(days: 7);

  /// Nulo nas primeiras horas da semana, quando a projeção ainda não diz nada.
  static WeekPace? of(double used, DateTime resetsAt, {DateTime? now}) {
    now ??= DateTime.now();
    final left = resetsAt.difference(now);
    if (left.isNegative || left > week) return null;
    final elapsed = 1 - left.inSeconds / week.inSeconds;
    if (elapsed < 0.05) return null;
    final expected = elapsed * 100;
    final projected = used / elapsed;
    final status = projected > 110
        ? PaceStatus.high
        : projected < 85
            ? PaceStatus.low
            : PaceStatus.onTrack;
    return WeekPace(expected, projected, status);
  }

  /// "fecha em ~153%": onde a semana termina mantendo o ritmo de agora.
  String get label => tr('fecha em ~{p}%', {'p': '${projected.clamp(0, 999).round()}'}); 
}

// ---- Relógio e calendário do mês ----

const _weekdaysShort = ['seg', 'ter', 'qua', 'qui', 'sex', 'sáb', 'dom'];

const _weekdayFull = [
  'segunda-feira',
  'terça-feira',
  'quarta-feira',
  'quinta-feira',
  'sexta-feira',
  'sábado',
  'domingo',
];

const _monthNames = [
  'janeiro',
  'fevereiro',
  'março',
  'abril',
  'maio',
  'junho',
  'julho',
  'agosto',
  'setembro',
  'outubro',
  'novembro',
  'dezembro',
];

/// Hora para o relógio digital (e para o rótulo do analógico): 24 horas com
/// zero à esquerda, ou 12 horas com AM/PM; segundos só quando pedidos.
String clockTimeLabel(DateTime now, {bool h24 = true, bool seconds = false}) {
  String two(int n) => n.toString().padLeft(2, '0');
  final hour = h24 ? now.hour : (now.hour % 12 == 0 ? 12 : now.hour % 12);
  var time = '${h24 ? two(hour) : hour}:${two(now.minute)}';
  if (seconds) time += ':${two(now.second)}';
  if (!h24) time += now.hour < 12 ? ' AM' : ' PM';
  return time;
}

/// Data para debaixo do relógio. Sem [format] (ou desconhecido): "sex, 18/12",
/// como sempre foi; "year" acrescenta o ano ("sex, 18/12/2026"); "long" escreve
/// tudo ("sexta-feira, 18 de dezembro de 2026"). A ordem de dia e mês vem do
/// arquivo do idioma (inglês: mês/dia).
String clockDateLabel(DateTime now, [String? format]) {
  String two(int n) => n.toString().padLeft(2, '0');
  switch (format) {
    case 'long':
      return tr('{weekday}, {day} de {month} de {year}', {
        'weekday': tr(_weekdayFull[now.weekday - 1]),
        'day': '${now.day}',
        'month': tr(_monthNames[now.month - 1]),
        'year': '${now.year}',
      });
    case 'year':
      return '${tr(_weekdaysShort[now.weekday - 1])}, ${tr('{day}/{month}/{year}', {
            'day': two(now.day),
            'month': two(now.month),
            'year': '${now.year}',
          })}';
    default:
      return '${tr(_weekdaysShort[now.weekday - 1])}, ${tr('{day}/{month}', {'day': two(now.day), 'month': two(now.month)})}';
  }
}

/// "dezembro de 2026" — o título da grade e a linha de baixo da folha do dia.
String monthYearLabel(DateTime d) => tr('{month} de {year}', {
      'month': tr(_monthNames[d.month - 1]),
      'year': '${d.year}',
    });

/// Nome do período do progresso do tempo (também é o rótulo padrão do botão).
String timePeriodLabel(String? period) => switch (period) {
      'week' => 'Semana',
      'month' => 'Mês',
      'year' => 'Ano',
      _ => 'Dia',
    };

/// Início e fim do período (hoje, esta semana desde segunda, este mês ou este ano).
({DateTime start, DateTime end}) timePeriodBounds(DateTime now, String? period) {
  final dayStart = DateTime(now.year, now.month, now.day);
  return switch (period) {
    'week' => (
        start: dayStart.subtract(Duration(days: now.weekday - 1)),
        end: dayStart.add(Duration(days: 8 - now.weekday))
      ),
    'month' => (start: DateTime(now.year, now.month, 1), end: DateTime(now.year, now.month + 1, 1)),
    'year' => (start: DateTime(now.year, 1, 1), end: DateTime(now.year + 1, 1, 1)),
    _ => (start: dayStart, end: dayStart.add(const Duration(days: 1))),
  };
}

/// Fração decorrida do período, de 0 a 1.
double timeProgressFraction(DateTime now, String? period) {
  final (start: start, end: end) = timePeriodBounds(now, period);
  final total = end.difference(start).inMicroseconds;
  if (total <= 0) return 0;
  return now.difference(start).inMicroseconds / total;
}

/// "42%" — com uma casa quando a porcentagem é pequena (começo do ano, por exemplo).
String timeProgressPercent(double fraction) {
  final v = fraction * 100;
  return decimalText(v < 10 ? v.toStringAsFixed(1) : v.toStringAsFixed(0));
}

/// "faltam 10 h 24 min" no dia; dias restantes nos períodos longos.
String timeRemainingLabel(DateTime now, String? period) {
  final rem = timePeriodBounds(now, period).end.difference(now);
  if (period != 'day' && rem.inDays >= 1) {
    return tr('{n} dias restantes', {'n': '${rem.inDays}'});
  }
  return plainDuration(rem);
}

/// Ângulos dos ponteiros do relógio analógico, em radianos: 0 no topo (12h),
/// no sentido horário. Hora e minuto andam contínuos (com os segundos neles);
/// o de segundos só vem quando [showSeconds].
({double hour, double minute, double? second}) analogAngles(DateTime now,
    {bool showSeconds = false}) {
  final s = now.second + now.millisecond / 1000;
  final m = now.minute + s / 60;
  final h = (now.hour % 12) + m / 60;
  return (
    hour: h * math.pi / 6,
    minute: m * math.pi / 30,
    second: showSeconds ? s * math.pi / 30 : null,
  );
}

/// Os 42 dias da grade do mês (6 semanas fixas), começando na segunda —
/// ou no domingo, se [sundayFirst]. Os dias de outros meses vêm no começo e
/// no fim; quem desenha decide se os mostra.
List<DateTime> monthGridDays(int year, int month, {bool sundayFirst = false}) {
  final first = DateTime(year, month, 1);
  final weekStart = sundayFirst ? DateTime.sunday : DateTime.monday;
  final offset = (first.weekday - weekStart + 7) % 7;
  final start = first.subtract(Duration(days: offset));
  return List.generate(42, (i) => start.add(Duration(days: i)));
}

/// O botão comporta a grade legível do mês? Abaixo disso, o calendário do mês
/// cai para a folha do dia de hoje.
bool monthFitsGrid(double width, double height) => width >= 160 && height >= 140;

/// Chave de um dia (aaaa-mm-dd) no fuso do aparelho, para comparar com os
/// dias que têm evento.
String dayKey(DateTime d) =>
    '${d.year}-${d.month.toString().padLeft(2, '0')}-${d.day.toString().padLeft(2, '0')}';

/// Duração curta e direta: "3 h 12 min", "45 min".
String plainDuration(Duration d) {
  if (d.inHours >= 1) return '${d.inHours} h ${d.inMinutes % 60} min';
  return '${d.inMinutes} min';
}

/// Cidades do relógio mundial (rótulo é chave de tradução; fuso é o que o PC usa).
const worldClockCities = [
  (zone: 'America/Sao_Paulo', label: 'São Paulo'),
  (zone: 'America/New_York', label: 'Nova York'),
  (zone: 'America/Chicago', label: 'Chicago'),
  (zone: 'America/Los_Angeles', label: 'Los Angeles'),
  (zone: 'Europe/London', label: 'Londres'),
  (zone: 'Europe/Lisbon', label: 'Lisboa'),
  (zone: 'Europe/Paris', label: 'Paris'),
  (zone: 'Asia/Tokyo', label: 'Tóquio'),
  (zone: 'Australia/Sydney', label: 'Sydney'),
];

/// Nome da cidade de um fuso do relógio mundial; fuso fora da lista vira o nome dele.
String worldClockCityLabel(String zone) {
  for (final c in worldClockCities) {
    if (c.zone == zone) return tr(c.label);
  }
  final last = zone.split('/').last.replaceAll('_', ' ');
  return last.isEmpty ? zone : last;
}

/// Fase da lua (0 = nova, 0,5 = cheia) pelo ciclo sinódico a partir de uma lua nova conhecida.
double moonPhaseFraction(DateTime now) {
  const synodicDays = 29.530588853;
  final epoch = DateTime.utc(2000, 1, 6, 18, 14);
  final days = now.toUtc().difference(epoch).inMicroseconds / Duration.microsecondsPerDay;
  return (days / synodicDays) % 1;
}

/// Lua estilizada: círculo aceso com a sombra deslocada conforme a fase.
class _MoonPainter extends CustomPainter {
  _MoonPainter(this.fraction, this.color);
  final double fraction;
  final Color color;

  @override
  void paint(Canvas canvas, Size size) {
    final center = Offset(size.width / 2, size.height / 2);
    final r = math.min(size.width, size.height) / 2 - 1;
    if (r <= 0) return;
    canvas.drawCircle(center, r, Paint()..color = color.withValues(alpha: 0.22));
    // A sombra desliza de cima do disco (lua nova) para fora dele (cheia).
    final shadowX = -(1 - 2 * fraction) * r * 1.15;
    canvas.save();
    canvas.clipPath(Path()..addOval(Rect.fromCircle(center: center, radius: r)));
    canvas.drawCircle(center + Offset(shadowX, 0), r, Paint()..color = color);
    canvas.restore();
  }

  @override
  bool shouldRepaint(_MoonPainter old) => old.fraction != fraction || old.color != color;
}

/// Dias com pelo menos um evento, das linhas que o PC manda para o
/// calendário do mês. Linha sem data válida é ignorada.
Set<String> monthEventDays(Iterable<Map> rows) {
  final days = <String>{};
  for (final r in rows) {
    final at = DateTime.tryParse('${r['resetsAt'] ?? ''}')?.toLocal();
    if (at != null) days.add(dayKey(at));
  }
  return days;
}

/// Abreviação do mês ("dez") para o bloco de data de um evento da agenda.
String monthAbbrLabel(DateTime d) => tr(_monthNames[d.month - 1]).substring(0, 3);

/// Data de um evento para a segunda linha do botão grande da agenda:
/// "hoje · 17:40" no dia de hoje; senão "sexta-feira · 17:40", com o ano
/// quando o evento é de outro ano.
String calendarEventDateLabel(DateTime at, {DateTime? now}) {
  now ??= DateTime.now();
  String two(int n) => n.toString().padLeft(2, '0');
  final time = '${two(at.hour)}:${two(at.minute)}';
  final sameDay = at.year == now.year && at.month == now.month && at.day == now.day;
  if (sameDay) return '${tr('hoje')} · $time';
  final year = at.year != now.year ? ' ${at.year}' : '';
  return '${tr(_weekdayFull[at.weekday - 1])} · $time$year';
}

/// O botão comporta a agenda grande (bloco de data + data por extenso)?
bool calendarIsRoomy(double width, double height) => width >= 140 && height >= 160;

/// Quantos eventos cabem na altura do botão (o resto fica de fora).
/// [stacked] é o botão estreito, de duas linhas por evento.
int calendarRowsFit(double height, {required bool roomy, bool stacked = false}) {
  if (stacked) return ((height - 20) / 30).floor().clamp(1, 99);
  final available = height - (roomy ? 26 : 27);
  return (available / (roomy ? 51 : 24)).floor().clamp(1, 99);
}

/// Mostrador analógico: círculo com 60 marquinhas (a cada 5, mais grossa),
/// ponteiros de hora/minuto na cor do texto e o de segundos no destaque.
class _AnalogClockPainter extends CustomPainter {
  _AnalogClockPainter({
    required this.now,
    required this.showSeconds,
    required this.foreground,
    required this.accent,
  });

  final DateTime now;
  final bool showSeconds;
  final Color foreground;
  final Color accent;

  @override
  void paint(Canvas canvas, Size size) {
    final side = math.min(size.width, size.height);
    if (side <= 0) {
      return;
    }
    final center = Offset(size.width / 2, size.height / 2);
    final r = side / 2 - 2;

    canvas.drawCircle(
        center,
        r,
        Paint()
          ..color = foreground.withValues(alpha: 0.06)
          ..style = PaintingStyle.fill);
    canvas.drawCircle(
        center,
        r,
        Paint()
          ..color = foreground.withValues(alpha: 0.35)
          ..style = PaintingStyle.stroke
          ..strokeWidth = math.max(1, side * 0.015));

    for (var i = 0; i < 60; i++) {
      final hourTick = i % 5 == 0;
      final a = i * math.pi / 30;
      final dir = Offset(math.sin(a), -math.cos(a));
      canvas.drawLine(
        center + dir * r * (hourTick ? 0.82 : 0.90),
        center + dir * r * 0.97,
        Paint()
          ..color = foreground.withValues(alpha: hourTick ? 0.85 : 0.35)
          ..strokeWidth = math.max(hourTick ? 1.5 : 0.8, side * (hourTick ? 0.02 : 0.008))
          ..strokeCap = StrokeCap.round,
      );
    }

    final angles = analogAngles(now, showSeconds: showSeconds);
    void hand(double angle, double length, double width, Color color) {
      final dir = Offset(math.sin(angle), -math.cos(angle));
      canvas.drawLine(
        center - dir * (length * 0.18),
        center + dir * length,
        Paint()
          ..color = color
          ..strokeWidth = width
          ..strokeCap = StrokeCap.round,
      );
    }

    hand(angles.hour, r * 0.52, math.max(2.5, side * 0.045), foreground);
    hand(angles.minute, r * 0.78, math.max(2, side * 0.03), foreground);
    if (angles.second != null) {
      hand(angles.second!, r * 0.88, math.max(1, side * 0.015), accent);
    }
    canvas.drawCircle(center, math.max(2, side * 0.035), Paint()..color = foreground);
  }

  @override
  bool shouldRepaint(_AnalogClockPainter old) =>
      old.now != now ||
      old.showSeconds != showSeconds ||
      old.foreground != foreground ||
      old.accent != accent;
}
