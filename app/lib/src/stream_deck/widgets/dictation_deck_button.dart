import 'package:droiddeck/core/core.dart';
import 'package:flutter/material.dart';
import 'package:speech_to_text/speech_to_text.dart';

import '../buttons/colors.dart';

/// Tipo de botão ditado por voz (dynamicType): tocar no microfone fala, o
/// aparelho reconhece e o PC digita no app em foco. Criar esse botão é coisa
/// do configurador (tipo privilegiado).
const dictationTypes = {'dictation'};

class DictationDeckButton extends StatefulWidget {
  final DeckButton button;
  final VoidCallback onTap;
  final VoidCallback onLongPress;

  /// No configurador do PC o botão é arrastável para mudar de casa: aí só mostra.
  final bool interactive;

  const DictationDeckButton({
    super.key,
    required this.button,
    required this.onTap,
    required this.onLongPress,
    this.interactive = true,
  });

  @override
  State<DictationDeckButton> createState() => _DictationDeckButtonState();
}

class _DictationDeckButtonState extends State<DictationDeckButton> {
  SpeechToText? _speech;
  bool _listening = false;
  String _text = '';

  DroidDeckClient get _client => Injector.get<DroidDeckClient>();

  @override
  void dispose() {
    _speech?.stop();
    super.dispose();
  }

  Future<void> _send(String text) async {
    final trimmed = text.trim();
    if (trimmed.isEmpty) return;
    try {
      await _client.postJson('/api/input/type', {'text': trimmed});
    } catch (_) {}
  }

  Future<void> _toggle() async {
    if (!widget.interactive) return;
    final speech = _speech ??= SpeechToText();
    if (_listening) {
      await speech.stop();
      if (mounted) setState(() => _listening = false);
      await _send(_text);
      if (mounted) setState(() => _text = '');
      return;
    }
    bool available;
    try {
      // Sem serviço de fala no aparelho (LineageOS sem Google), o initialize
      // pode nunca responder: o timeout vira "Microfone indisponível" na tela.
      available = await speech
          .initialize(
            onStatus: (status) {
              if (!mounted) return;
              if (status == 'done' || status == 'notListening') {
                setState(() => _listening = false);
              }
            },
            onError: (_) {
              if (mounted) setState(() => _listening = false);
            },
          )
          .timeout(const Duration(seconds: 5), onTimeout: () => false);
    } catch (_) {
      available = false;
    }
    if (!mounted) return;
    if (!available) {
      setState(() => _text = tr('Microfone indisponível'));
      return;
    }
    setState(() {
      _listening = true;
      _text = '';
    });
    await speech.listen(
      onResult: (result) {
        if (!mounted) return;
        setState(() => _text = result.recognizedWords);
        if (result.finalResult) {
          _send(result.recognizedWords);
          setState(() {
            _listening = false;
            _text = '';
          });
        }
      },
      listenOptions: SpeechListenOptions(
        listenMode: ListenMode.dictation,
        localeId: (await speech.systemLocale())?.localeId,
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    final label = (widget.button.label?.isNotEmpty ?? false) ? widget.button.label! : tr('Ditado por voz');
    return DeckTile(
      color: parseHexColor(widget.button.backgroundColor),
      onTap: widget.onTap,
      onLongPress: widget.onLongPress,
      child: Builder(builder: (context) {
        final fg = DeckTile.foregroundOf(context);
        final listeningColor = _listening ? Colors.redAccent : fg;
        return Padding(
          padding: const EdgeInsets.all(6),
          child: Column(
            mainAxisAlignment: MainAxisAlignment.center,
            children: [
              // Só o ícone alterna o ditado: o resto do botão continua indo
              // ao editor no modo de edição, como os demais botões.
              GestureDetector(
                behavior: HitTestBehavior.opaque,
                onTap: widget.interactive ? _toggle : null,
                child: Padding(
                  padding: const EdgeInsets.all(6),
                  child: Icon(_listening ? Icons.mic : Icons.mic_none,
                      size: 26, color: listeningColor),
                ),
              ),
              Text(label,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: TextStyle(fontSize: 11, color: fg.withValues(alpha: 0.8))),
              if (_text.isNotEmpty)
                Flexible(
                  child: Text(_text,
                      textAlign: TextAlign.center,
                      maxLines: 2,
                      overflow: TextOverflow.ellipsis,
                      style: TextStyle(fontSize: 10, color: fg.withValues(alpha: 0.65))),
                )
              else if (_listening)
                Text(tr('Ouvindo…'),
                    style: TextStyle(fontSize: 10, color: fg.withValues(alpha: 0.65))),
            ],
          ),
        );
      }),
    );
  }
}
