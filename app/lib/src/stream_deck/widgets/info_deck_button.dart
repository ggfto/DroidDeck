import 'dart:async';
import 'dart:convert';

import 'package:droiddeck/core/core.dart';
import 'package:droiddeck/src/services/signalr_service.dart';
import 'package:flutter/material.dart';

/// Tipos de botão de informação (dynamicType) desenhados por [InfoDeckButton].
const infoTypes = {
  'clock',
  'weather',
  'now_playing',
  'command',
  'url',
  'notifications',
  'ai_usage',
  'ai_sessions',
  'website_status',
  'calendar',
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
  Timer? _clock;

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
    if (_type == 'clock') {
      _clock = Timer.periodic(const Duration(seconds: 1), (_) {
        if (mounted) setState(() {});
      });
    }
  }

  @override
  void dispose() {
    _clock?.cancel();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    return DeckTile(
      color: widget.color,
      onTap: _toggleOnTap ? _toggleMedia : widget.onTap,
      onLongPress: widget.onLongPress,
      child: switch (_type) {
        'clock' => _buildClock(),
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

  static const _weekdays = ['seg', 'ter', 'qua', 'qui', 'sex', 'sáb', 'dom'];

  Widget _buildClock() {
    final now = DateTime.now();
    final h24 = _params['format24'] != 'false';
    final seconds = _params['showSeconds'] == 'true';
    final date = _params['showDate'] != 'false';
    String two(int n) => n.toString().padLeft(2, '0');
    final hour = h24 ? now.hour : (now.hour % 12 == 0 ? 12 : now.hour % 12);
    var time = '${h24 ? two(hour) : hour}:${two(now.minute)}';
    if (seconds) time += ':${two(now.second)}';
    if (!h24) time += now.hour < 12 ? ' AM' : ' PM';
    return Padding(
      padding: const EdgeInsets.all(4),
      child: Column(
        mainAxisAlignment: MainAxisAlignment.center,
        children: [
          if (_label != null) _small(_label!),
          _big(time),
          if (date)
            // A ordem de dia e mês vem do arquivo do idioma (inglês: mês/dia).
            _small('${tr(_weekdays[now.weekday - 1])}, ' +
                tr('{day}/{month}', {'day': two(now.day), 'month': two(now.month)})),
        ],
      ),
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
                'budget' => tr('Orçamento'),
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
      final roomy = c.maxHeight >= 120;
      final fg = DeckTile.foregroundOf(context);
      Widget row(Map r) {
        final pctRaw = (r['percent'] as num?)?.toDouble();
        final pct = pctRaw ?? 0;
        final count = (r['count'] as num?)?.toInt();
        final valueText = r['text'] as String?;
        final resets = DateTime.tryParse('${r['resetsAt'] ?? ''}')?.toLocal();
        final name = switch (r['key']) {
          'session' => tr('5 horas'),
          'budget' => tr('Orçamento'),
          'month_tokens' => tr('Tokens no mês'),
          'month_requests' => tr('Requisições no mês'),
          _ => tr('Semana'),
        };
        // Semana: compara com o ritmo que fecharia a semana em 100%.
        final pace = r['key'] == 'week' && resets != null ? WeekPace.of(pct, resets) : null;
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

      return Padding(
        padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 4),
        child: Column(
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

  Widget _buildCalendar(List<Map> rows) {
    return Padding(
      padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 4),
      child: Column(
        mainAxisAlignment: MainAxisAlignment.center,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          _small(_label ?? tr('Calendário')),
          const SizedBox(height: 2),
          if (rows.isEmpty)
            _small(tr('Nada na agenda'))
          else
            for (final r in rows.take(3))
              Padding(
                padding: const EdgeInsets.only(top: 2),
                child: Row(children: [
                  Text(
                      resetLabel(
                          DateTime.tryParse('${r['resetsAt'] ?? ''}')?.toLocal() ?? DateTime.now()),
                      style: const TextStyle(fontSize: 10, fontWeight: FontWeight.w600)),
                  const SizedBox(width: 6),
                  Expanded(
                    child: Text('${r['text'] ?? ''}',
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: const TextStyle(fontSize: 11)),
                  ),
                ]),
              ),
        ],
      ),
    );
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
      _ => Colors.grey,
    };

IconData aiProviderIcon(String provider) => switch (provider) {
      'claude' => Icons.auto_awesome,
      'codex' => Icons.code,
      'opencode' => Icons.terminal,
      _ => Icons.smart_toy,
    };

/// Nome da ferramenta de IA no título do botão; provider desconhecido cai no Claude, o padrão.
String aiProviderName(String? provider) => switch (provider) {
      'codex' => 'Codex',
      'opencode' => 'OpenCode',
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
