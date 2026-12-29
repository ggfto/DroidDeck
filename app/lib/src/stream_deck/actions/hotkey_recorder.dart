import 'package:droiddeck/core/core.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';

/// Teclas modificadoras isoladas que não encerram a gravação sozinhas.
bool isModifierKey(LogicalKeyboardKey key) =>
    key == LogicalKeyboardKey.controlLeft ||
    key == LogicalKeyboardKey.controlRight ||
    key == LogicalKeyboardKey.control ||
    key == LogicalKeyboardKey.shiftLeft ||
    key == LogicalKeyboardKey.shiftRight ||
    key == LogicalKeyboardKey.shift ||
    key == LogicalKeyboardKey.altLeft ||
    key == LogicalKeyboardKey.altRight ||
    key == LogicalKeyboardKey.alt ||
    key == LogicalKeyboardKey.metaLeft ||
    key == LogicalKeyboardKey.metaRight ||
    key == LogicalKeyboardKey.meta;

/// Converte uma tecla física + modificadores para a sintaxe de atalho do DroidDeck
/// (`^` Ctrl, `+` Shift, `%` Alt, `#` Win, `{ENTER}`, `{F5}`, etc.).
/// Retorna `null` se for apenas uma tecla modificadora ou não reconhecida.
String? formatRecordedHotkey(
  LogicalKeyboardKey key, {
  bool ctrl = false,
  bool shift = false,
  bool alt = false,
  bool meta = false,
}) {
  if (isModifierKey(key)) return null;

  final main = _mainKeyToken(key);
  if (main == null) return null;

  final buf = StringBuffer();
  if (ctrl) buf.write('^');
  if (shift) buf.write('+');
  if (alt) buf.write('%');
  if (meta) buf.write('#');
  buf.write(main);
  return buf.toString();
}

String? _mainKeyToken(LogicalKeyboardKey key) {
  final special = <LogicalKeyboardKey, String>{
    LogicalKeyboardKey.enter: '{ENTER}',
    LogicalKeyboardKey.numpadEnter: '{ENTER}',
    LogicalKeyboardKey.tab: '{TAB}',
    LogicalKeyboardKey.escape: '{ESC}',
    LogicalKeyboardKey.backspace: '{BACKSPACE}',
    LogicalKeyboardKey.delete: '{DELETE}',
    LogicalKeyboardKey.insert: '{INSERT}',
    LogicalKeyboardKey.home: '{HOME}',
    LogicalKeyboardKey.end: '{END}',
    LogicalKeyboardKey.pageUp: '{PGUP}',
    LogicalKeyboardKey.pageDown: '{PGDN}',
    LogicalKeyboardKey.arrowUp: '{UP}',
    LogicalKeyboardKey.arrowDown: '{DOWN}',
    LogicalKeyboardKey.arrowLeft: '{LEFT}',
    LogicalKeyboardKey.arrowRight: '{RIGHT}',
    LogicalKeyboardKey.space: '{SPACE}',
    LogicalKeyboardKey.printScreen: '{PRTSC}',
    LogicalKeyboardKey.f1: '{F1}',
    LogicalKeyboardKey.f2: '{F2}',
    LogicalKeyboardKey.f3: '{F3}',
    LogicalKeyboardKey.f4: '{F4}',
    LogicalKeyboardKey.f5: '{F5}',
    LogicalKeyboardKey.f6: '{F6}',
    LogicalKeyboardKey.f7: '{F7}',
    LogicalKeyboardKey.f8: '{F8}',
    LogicalKeyboardKey.f9: '{F9}',
    LogicalKeyboardKey.f10: '{F10}',
    LogicalKeyboardKey.f11: '{F11}',
    LogicalKeyboardKey.f12: '{F12}',
    LogicalKeyboardKey.f13: '{F13}',
    LogicalKeyboardKey.f14: '{F14}',
    LogicalKeyboardKey.f15: '{F15}',
    LogicalKeyboardKey.f16: '{F16}',
    LogicalKeyboardKey.f17: '{F17}',
    LogicalKeyboardKey.f18: '{F18}',
    LogicalKeyboardKey.f19: '{F19}',
    LogicalKeyboardKey.f20: '{F20}',
    LogicalKeyboardKey.f21: '{F21}',
    LogicalKeyboardKey.f22: '{F22}',
    LogicalKeyboardKey.f23: '{F23}',
    LogicalKeyboardKey.f24: '{F24}',
  };
  final hit = special[key];
  if (hit != null) return hit;

  final label = key.keyLabel.trim();
  if (label.length == 1) return label.toUpperCase();
  return null;
}

/// Abre um diálogo que captura a combinação pressionada no teclado e devolve no formato DroidDeck.
Future<String?> showHotkeyRecorderDialog(BuildContext context, {String initial = ''}) {
  return showDialog<String>(
    context: context,
    builder: (_) => _HotkeyRecorderDialog(initial: initial),
  );
}

class _HotkeyRecorderDialog extends StatefulWidget {
  final String initial;

  const _HotkeyRecorderDialog({required this.initial});

  @override
  State<_HotkeyRecorderDialog> createState() => _HotkeyRecorderDialogState();
}

class _HotkeyRecorderDialogState extends State<_HotkeyRecorderDialog> {
  final _focusNode = FocusNode();
  late String _captured = widget.initial;

  @override
  void dispose() {
    _focusNode.dispose();
    super.dispose();
  }

  KeyEventResult _onKey(FocusNode node, KeyEvent event) {
    if (event is! KeyDownEvent) return KeyEventResult.ignored;
    final kb = HardwareKeyboard.instance;
    final formatted = formatRecordedHotkey(
      event.logicalKey,
      ctrl: kb.isControlPressed,
      shift: kb.isShiftPressed,
      alt: kb.isAltPressed,
      meta: kb.isMetaPressed,
    );
    if (formatted != null) {
      setState(() => _captured = formatted);
      return KeyEventResult.handled;
    }
    return KeyEventResult.handled;
  }

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    return AlertDialog(
      title: Text(tr('Gravar atalho')),
      content: Focus(
        focusNode: _focusNode,
        autofocus: true,
        onKeyEvent: _onKey,
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Text(
              tr('Pressione no teclado a combinação desejada (ex.: Ctrl+Shift+M, F5, Alt+Tab).'),
              style: TextStyle(fontSize: 13, color: scheme.onSurfaceVariant),
            ),
            const SizedBox(height: 16),
            Container(
              padding: const EdgeInsets.symmetric(vertical: 18, horizontal: 16),
              decoration: BoxDecoration(
                color: scheme.surfaceContainerHighest,
                borderRadius: BorderRadius.circular(10),
                border: Border.all(color: scheme.primary),
              ),
              child: Text(
                _captured.isEmpty ? tr('Aguardando teclas…') : _captured,
                textAlign: TextAlign.center,
                style: TextStyle(
                  fontFamily: 'monospace',
                  fontSize: 22,
                  fontWeight: FontWeight.bold,
                  color: _captured.isEmpty ? scheme.onSurfaceVariant : scheme.primary,
                ),
              ),
            ),
          ],
        ),
      ),
      actions: [
        TextButton(
          onPressed: () => setState(() => _captured = ''),
          child: Text(tr('Limpar')),
        ),
        TextButton(
          onPressed: () => Navigator.pop(context),
          child: Text(tr('Cancelar')),
        ),
        FilledButton(
          onPressed: _captured.isEmpty ? null : () => Navigator.pop(context, _captured),
          child: Text(tr('Usar atalho')),
        ),
      ],
    );
  }
}
