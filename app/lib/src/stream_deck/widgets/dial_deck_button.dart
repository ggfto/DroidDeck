import 'dart:async';
import 'dart:math' as math;

import 'package:droiddeck/core/core.dart';
import 'package:droiddeck/src/services/signalr_service.dart';
import 'package:flutter/material.dart';

import '../buttons/colors.dart';

/// Tipos de botão dial rotativo nativo (dynamicType).
const nativeDialTypes = {'dial'};

/// Botão rotativo (estilo Stream Deck+): gire o dedo (ou arraste) para ajustar volume,
/// brilho de monitor/luz ou incrementar/decrementar uma variável `$(nome)`; toque no centro
/// para executar a ação normal do botão (ex.: mutar, alternar luz, zerar variável).
class DialDeckButton extends StatefulWidget {
  final DeckButton button;
  final VoidCallback onTap;
  final VoidCallback onLongPress;

  /// No configurador do PC o botão é arrastável na grade: lá o dial só exibe o visual.
  final bool interactive;

  const DialDeckButton({
    super.key,
    required this.button,
    required this.onTap,
    required this.onLongPress,
    this.interactive = true,
  });

  @override
  State<DialDeckButton> createState() => _DialDeckButtonState();
}

class _DialDeckButtonState extends State<DialDeckButton> {
  double? _value;
  double _min = 0;
  double _max = 100;
  bool _mute = false;
  String? _serverLabel;
  String? _error;

  bool _dragging = false;
  double _dragAccum = 0;
  Timer? _poll;
  Timer? _sendTimer;
  double? _pendingSlider;
  double _pendingVarDelta = 0;

  String get _target => widget.button.dynamicParameters?['target'] ?? 'output';
  bool get _isVariable => _target == 'variable';
  String get _varName => (widget.button.dynamicParameters?['variable'] ?? '').trim();
  double get _step =>
      (double.tryParse(widget.button.dynamicParameters?['step'] ?? '') ?? 1).abs().clamp(0.1, 1000.0);

  Map<String, String> get _params =>
      Map.of(widget.button.dynamicParameters ?? const {})..remove('target');

  DroidDeckClient get _client => Injector.get<DroidDeckClient>();

  @override
  void initState() {
    super.initState();
    _syncBounds();
    if (!_isVariable) {
      _refresh();
      _poll = Timer.periodic(const Duration(seconds: 3), (_) {
        if (!_dragging) _refresh();
      });
    }
  }

  void _syncBounds() {
    if (_isVariable) {
      _min = double.tryParse(widget.button.dynamicParameters?['min'] ?? '') ?? 0;
      _max = double.tryParse(widget.button.dynamicParameters?['max'] ?? '') ?? 100;
      if (_max <= _min) _max = _min + 100;
    } else {
      _min = 0;
      _max = _target == 'discord_user' ? 200 : 100;
    }
  }

  @override
  void didUpdateWidget(DialDeckButton old) {
    super.didUpdateWidget(old);
    if (old.button.dynamicParameters != widget.button.dynamicParameters) {
      _syncBounds();
      if (!_isVariable) _refresh();
    }
  }

  @override
  void dispose() {
    _poll?.cancel();
    _sendTimer?.cancel();
    super.dispose();
  }

  Future<void> _refresh() async {
    if (_isVariable) return;
    Map<String, dynamic>? state;
    String? error;
    try {
      state = await _client.getSlider(_target, _params);
    } catch (e) {
      error = '$e'.replaceFirst('Exception: ', '');
    }
    if (!mounted || _dragging) return;
    setState(() {
      _error = error;
      _value = (state?['volume'] as num?)?.toDouble();
      _max = ((state?['max'] as num?)?.toDouble() ?? 100).clamp(1, 1e9);
      _mute = state?['mute'] == true;
      _serverLabel = state?['label'] as String?;
    });
  }

  void _scheduleSendSlider(double value) {
    _pendingSlider = value;
    if (_sendTimer?.isActive ?? false) return;
    _flush();
    _sendTimer = Timer(const Duration(milliseconds: 80), _flush);
  }

  void _scheduleSendVarDelta(double delta) {
    _pendingVarDelta += delta;
    if (_sendTimer?.isActive ?? false) return;
    _flush();
    _sendTimer = Timer(const Duration(milliseconds: 80), _flush);
  }

  void _flush() {
    if (_isVariable) {
      final delta = _pendingVarDelta;
      _pendingVarDelta = 0;
      if (delta != 0 && _varName.isNotEmpty) {
        _client.postJson('/api/remote/variable/${Uri.encodeComponent(_varName)}', {
          'operation': 'increment',
          'step': delta,
        }).catchError((_) => null);
      }
      return;
    }
    final v = _pendingSlider;
    _pendingSlider = null;
    if (v != null) _client.setSlider(_target, _params, v.round());
  }

  double? _readVariableValue() {
    if (_varName.isEmpty) return null;
    try {
      final raw = Injector.get<SignalRService>().stateOf('ReceiveVariablesState')['values'];
      if (raw is Map) {
        for (final e in raw.entries) {
          if ('${e.key}'.toLowerCase() == _varName.toLowerCase()) {
            return double.tryParse('${e.value}');
          }
        }
      }
    } catch (_) {}
    return null;
  }

  void _onPanUpdate(DragUpdateDetails d) {
    // Direita / cima aumenta; esquerda / baixo diminui.
    final deltaPx = d.delta.dx - d.delta.dy;
    _dragAccum += deltaPx;

    if (_isVariable) {
      const pxPerTick = 14.0;
      final ticks = (_dragAccum / pxPerTick).truncate();
      if (ticks == 0) return;
      _dragAccum -= ticks * pxPerTick;
      final delta = ticks * _step;
      final base = _value ?? _readVariableValue() ?? _min;
      setState(() => _value = base + delta);
      _scheduleSendVarDelta(delta);
      return;
    }

    const pxPerStep = 2.0;
    final steps = (_dragAccum / pxPerStep).truncate();
    if (steps == 0) return;
    _dragAccum -= steps * pxPerStep;
    final next = ((_value ?? 0) + steps).clamp(_min, _max).toDouble();
    if (next == _value) return;
    setState(() => _value = next);
    _scheduleSendSlider(next);
  }

  void _onPanEnd() {
    _dragging = false;
    _dragAccum = 0;
    _sendTimer?.cancel();
    _flush();
  }

  static const _lights = {'tuya', 'homeassistant', 'hue', 'govee', 'keylight'};

  IconData get _icon {
    final off = _mute || (_value != null && _value! <= _min);
    if (_isVariable) return Icons.tune;
    if (_lights.contains(_target)) return off ? Icons.lightbulb_outline : Icons.lightbulb;
    return switch (_target) {
      'input' => off ? Icons.mic_off : Icons.mic,
      'monitor' => Icons.brightness_6,
      'discord_user' => off ? Icons.volume_off : Icons.record_voice_over,
      _ => off ? Icons.volume_off : Icons.volume_up,
    };
  }

  String _formatValue(double? v) {
    if (v == null) return '—';
    if (_isVariable) {
      return v == v.roundToDouble() ? '${v.round()}' : v.toStringAsFixed(1);
    }
    return '${v.round()}%';
  }

  @override
  Widget build(BuildContext context) {
    final color = parseHexColor(widget.button.backgroundColor);
    final label = widget.button.label?.isNotEmpty == true
        ? widget.button.label!
        : switch (_target) {
            'variable' => _varName.isNotEmpty ? _varName : tr('Variável'),
            'input' => tr('Microfone'),
            'app' => _params['app'] ?? tr('App'),
            'monitor' => tr('Brilho'),
            'obs' => _params['inputName'] ?? 'OBS',
            _ when _serverLabel?.isNotEmpty == true => _serverLabel!,
            _ when _lights.contains(_target) => tr('Luz'),
            _ => tr('Volume'),
          };

    return Watch((context) {
      final liveVal = _isVariable && !_dragging ? (_readVariableValue() ?? _value) : _value;
      final fraction = liveVal == null
          ? 0.0
          : ((liveVal - _min) / (_max - _min)).clamp(0.0, 1.0);
      final accent = Theme.of(context).colorScheme.primary;

      return DeckTile(
        color: color,
        onTap: widget.onTap,
        onLongPress: widget.onLongPress,
        child: LayoutBuilder(builder: (context, c) {
          final fg = DeckTile.foregroundOf(context);
          final side = math.min(c.maxWidth, c.maxHeight);
          final content = Padding(
            padding: const EdgeInsets.all(6),
            child: Stack(
              alignment: Alignment.center,
              children: [
                SizedBox.square(
                  dimension: (side - 8).clamp(24.0, double.infinity),
                  child: CustomPaint(
                    painter: _DialPainter(
                      fraction: fraction,
                      trackColor: fg.withValues(alpha: 0.16),
                      activeColor: _mute ? fg.withValues(alpha: 0.35) : accent,
                      thumbColor: fg,
                    ),
                  ),
                ),
                Padding(
                  padding: EdgeInsets.all((side * 0.16).clamp(8.0, 22.0)),
                  child: FittedBox(
                    fit: BoxFit.scaleDown,
                    child: Column(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        Icon(_error != null ? Icons.link_off : _icon, size: 16, color: fg),
                        Text(
                          _formatValue(liveVal),
                          style: TextStyle(
                            color: fg,
                            fontWeight: FontWeight.w800,
                            fontSize: 15,
                          ),
                        ),
                        Text(
                          _error ?? label,
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: TextStyle(color: fg.withValues(alpha: 0.8), fontSize: 10),
                        ),
                      ],
                    ),
                  ),
                ),
              ],
            ),
          );

          if (!widget.interactive) return content;
          return GestureDetector(
            behavior: HitTestBehavior.opaque,
            onPanStart: (_) {
              _dragging = true;
              _dragAccum = 0;
            },
            onPanUpdate: _onPanUpdate,
            onPanEnd: (_) => _onPanEnd(),
            onPanCancel: _onPanEnd,
            child: content,
          );
        }),
      );
    });
  }
}

class _DialPainter extends CustomPainter {
  final double fraction;
  final Color trackColor;
  final Color activeColor;
  final Color thumbColor;

  const _DialPainter({
    required this.fraction,
    required this.trackColor,
    required this.activeColor,
    required this.thumbColor,
  });

  @override
  void paint(Canvas canvas, Size size) {
    final center = size.center(Offset.zero);
    final stroke = (size.shortestSide * 0.085).clamp(4.0, 8.0);
    final radius = (size.shortestSide - stroke) / 2;
    if (radius <= 0) return;

    const startAngle = 3 * math.pi / 4; // 135°
    const sweepTotal = 3 * math.pi / 2; // 270°
    final rect = Rect.fromCircle(center: center, radius: radius);

    final trackPaint = Paint()
      ..color = trackColor
      ..style = PaintingStyle.stroke
      ..strokeWidth = stroke
      ..strokeCap = StrokeCap.round;
    canvas.drawArc(rect, startAngle, sweepTotal, false, trackPaint);

    final activeSweep = sweepTotal * fraction.clamp(0.0, 1.0);
    if (activeSweep > 0) {
      final activePaint = Paint()
        ..color = activeColor
        ..style = PaintingStyle.stroke
        ..strokeWidth = stroke
        ..strokeCap = StrokeCap.round;
      canvas.drawArc(rect, startAngle, activeSweep, false, activePaint);
    }

    final angle = startAngle + activeSweep;
    final knob = Offset(
      center.dx + radius * math.cos(angle),
      center.dy + radius * math.sin(angle),
    );
    canvas.drawCircle(knob, stroke * 0.65, Paint()..color = thumbColor);
  }

  @override
  bool shouldRepaint(covariant _DialPainter old) =>
      old.fraction != fraction ||
      old.trackColor != trackColor ||
      old.activeColor != activeColor ||
      old.thumbColor != thumbColor;
}
