import 'dart:async';

import 'package:droiddeck/core/core.dart';
import 'package:flutter/material.dart';

import '../buttons/colors.dart';

/// Tipo de botão trackpad (dynamicType): arrastar o dedo move o mouse do PC;
/// os dois botões embaixo são clique esquerdo e direito. Criar esse botão é
/// coisa do configurador (tipo privilegiado); usar, o celular usa normalmente.
const trackpadTypes = {'trackpad'};

class TrackpadDeckButton extends StatefulWidget {
  final DeckButton button;
  final VoidCallback onTap;
  final VoidCallback onLongPress;

  /// No configurador do PC o botão é arrastável para mudar de casa: aí só mostra.
  final bool interactive;

  const TrackpadDeckButton({
    super.key,
    required this.button,
    required this.onTap,
    required this.onLongPress,
    this.interactive = true,
  });

  @override
  State<TrackpadDeckButton> createState() => _TrackpadDeckButtonState();
}

class _TrackpadDeckButtonState extends State<TrackpadDeckButton> {
  Timer? _sendTimer;
  int _pendX = 0;
  int _pendY = 0;

  DroidDeckClient get _client => Injector.get<DroidDeckClient>();

  @override
  void dispose() {
    _sendTimer?.cancel();
    _flush();
    super.dispose();
  }

  /// Acumula o arraste e manda no máximo ~12 vezes por segundo, como o slider.
  void _accumulate(Offset delta) {
    // O dedo anda em pixels de tela; o mouse do PC, em outro tanto.
    _pendX += (delta.dx * 1.6).round();
    _pendY += (delta.dy * 1.6).round();
    if (_sendTimer?.isActive ?? false) return;
    _sendTimer = Timer(const Duration(milliseconds: 80), _flush);
  }

  void _flush() {
    if (_pendX == 0 && _pendY == 0) return;
    final dx = _pendX, dy = _pendY;
    _pendX = 0;
    _pendY = 0;
    _client.postJson('/api/input/move', {'dx': dx, 'dy': dy}).catchError((_) => null);
  }

  Future<void> _click(String button) async {
    try {
      await _client.postJson('/api/input/click', {'button': button});
    } catch (_) {}
  }

  @override
  Widget build(BuildContext context) {
    final label = (widget.button.label?.isNotEmpty ?? false) ? widget.button.label! : tr('Trackpad');
    return DeckTile(
      color: parseHexColor(widget.button.backgroundColor),
      onTap: widget.onTap,
      onLongPress: widget.onLongPress,
      child: LayoutBuilder(builder: (context, c) {
        final fg = DeckTile.foregroundOf(context);
        Widget clickZone(IconData icon, String button) => Expanded(
              child: GestureDetector(
                behavior: HitTestBehavior.opaque,
                onTap: widget.interactive ? () => _click(button) : null,
                child: Container(
                  height: 34,
                  alignment: Alignment.center,
                  decoration: BoxDecoration(
                    border: Border(
                      left: BorderSide(color: fg.withValues(alpha: 0.18)),
                      top: BorderSide(color: fg.withValues(alpha: 0.18)),
                    ),
                  ),
                  child: Icon(icon, size: 17, color: fg.withValues(alpha: 0.85)),
                ),
              ),
            );
        final bottomBar = widget.interactive
            ? Container(
                decoration: BoxDecoration(
                  border: Border(top: BorderSide(color: fg.withValues(alpha: 0.18))),
                ),
                child: Row(children: [
                  clickZone(Icons.touch_app_outlined, 'left'),
                  clickZone(Icons.pan_tool_outlined, 'right'),
                ]),
              )
            : const SizedBox(height: 34);
        final area = Stack(children: [
          Positioned.fill(
            child: Column(
              mainAxisAlignment: MainAxisAlignment.center,
              children: [
                Icon(Icons.mouse_outlined, size: 26, color: fg.withValues(alpha: 0.9)),
                const SizedBox(height: 2),
                Text(label,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: TextStyle(fontSize: 11, color: fg.withValues(alpha: 0.8))),
                const SizedBox(height: 34),
              ],
            ),
          ),
          if (widget.interactive)
            Positioned.fill(
              child: GestureDetector(
                behavior: HitTestBehavior.translucent,
                onPanUpdate: (d) => _accumulate(d.delta),
                onPanEnd: (_) => _flush(),
              ),
            ),
          Align(alignment: Alignment.bottomCenter, child: bottomBar),
        ]);
        return area;
      }),
    );
  }
}
