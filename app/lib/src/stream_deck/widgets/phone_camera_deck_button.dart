import 'dart:async';

import 'package:camera/camera.dart';
import 'package:droiddeck/core/core.dart';
import 'package:flutter/material.dart';

import '../buttons/colors.dart';

/// Tipo de botão câmera do celular (dynamicType): tocar no ícone liga a
/// transmissão — o PC recebe os quadros e serve como webcam (MJPEG para o OBS
/// usar como fonte de navegador). Criar o botão é coisa do configurador.
const phoneCameraTypes = {'phone_camera'};

class PhoneCameraDeckButton extends StatefulWidget {
  final DeckButton button;
  final VoidCallback onTap;
  final VoidCallback onLongPress;

  /// No configurador do PC o botão é arrastável para mudar de casa: aí só mostra.
  final bool interactive;

  const PhoneCameraDeckButton({
    super.key,
    required this.button,
    required this.onTap,
    required this.onLongPress,
    this.interactive = true,
  });

  @override
  State<PhoneCameraDeckButton> createState() => _PhoneCameraDeckButtonState();
}

class _PhoneCameraDeckButtonState extends State<PhoneCameraDeckButton> {
  CameraController? _cam;
  Timer? _timer;
  bool _on = false;
  bool _busy = false;
  String? _error;

  DroidDeckClient get _client => Injector.get<DroidDeckClient>();

  @override
  void dispose() {
    _timer?.cancel();
    _cam?.dispose();
    super.dispose();
  }

  Future<void> _toggle() async {
    if (!widget.interactive) return;
    if (_on) {
      await _stop();
      return;
    }
    try {
      final cameras = await availableCameras();
      if (cameras.isEmpty) throw Exception('no camera');
      final cam = cameras.firstWhere((c) => c.lensDirection == CameraLensDirection.back,
          orElse: () => cameras.first);
      final controller = CameraController(cam, ResolutionPreset.medium, enableAudio: false);
      _cam = controller;
      await controller.initialize();
      if (!mounted) {
        await controller.dispose();
        _cam = null;
        return;
      }
      setState(() {
        _on = true;
        _error = null;
      });
      _timer = Timer.periodic(const Duration(milliseconds: 700), (_) => _shoot());
      _shoot();
    } catch (_) {
      if (mounted) setState(() => _error = tr('Câmera indisponível'));
    }
  }

  Future<void> _stop() async {
    _timer?.cancel();
    _timer = null;
    final cam = _cam;
    _cam = null;
    if (mounted) setState(() => _on = false);
    await cam?.dispose();
  }

  /// Um quadro a cada batida do timer (o takePicture demora o bastante para
  /// não atropelar o anterior; _busy guarda a sobreposição).
  Future<void> _shoot() async {
    final controller = _cam;
    if (controller == null || _busy || !controller.value.isInitialized) return;
    _busy = true;
    try {
      final shot = await controller.takePicture();
      final bytes = await shot.readAsBytes();
      await _client.postBytes('/api/webcam/frame', bytes);
    } catch (_) {
      // Um quadro perdido não derruba a transmissão: o próximo vem em ~1 s.
    } finally {
      _busy = false;
    }
  }

  @override
  Widget build(BuildContext context) {
    final label =
        (widget.button.label?.isNotEmpty ?? false) ? widget.button.label! : tr('Câmera do celular');
    return DeckTile(
      color: parseHexColor(widget.button.backgroundColor),
      onTap: widget.onTap,
      onLongPress: widget.onLongPress,
      child: Builder(builder: (context) {
        final fg = DeckTile.foregroundOf(context);
        final cam = _cam;
        final previewing = _on && cam != null && cam.value.isInitialized;
        return Stack(children: [
          Positioned.fill(
            child: previewing
                ? ClipRRect(borderRadius: BorderRadius.circular(6), child: CameraPreview(cam))
                : Center(
                    child: Column(
                      mainAxisSize: MainAxisSize.min,
                      mainAxisAlignment: MainAxisAlignment.center,
                      children: [
                        Icon(Icons.videocam_outlined,
                            size: 26, color: fg.withValues(alpha: 0.85)),
                        if (_error != null)
                          Padding(
                            padding: const EdgeInsets.only(top: 2),
                            child: Text(_error!,
                                maxLines: 2,
                                textAlign: TextAlign.center,
                                overflow: TextOverflow.ellipsis,
                                style: TextStyle(fontSize: 9.5, color: fg.withValues(alpha: 0.65))),
                          ),
                      ],
                    ),
                  ),
          ),
          // Liga/desliga fica num ícone no canto: o resto do botão continua
          // abrindo o editor no modo de edição, como os demais.
          Positioned(
            top: 5,
            right: 5,
            child: GestureDetector(
              behavior: HitTestBehavior.opaque,
              onTap: widget.interactive ? _toggle : null,
              child: Container(
                padding: const EdgeInsets.all(5),
                decoration: BoxDecoration(
                  shape: BoxShape.circle,
                  color: _on ? Colors.redAccent : fg.withValues(alpha: 0.18),
                ),
                child: Icon(_on ? Icons.videocam : Icons.videocam_outlined,
                    size: 15, color: _on ? Colors.white : fg),
              ),
            ),
          ),
          if (!previewing)
            Positioned(
              bottom: 4,
              left: 4,
              right: 4,
              child: Text(label,
                  textAlign: TextAlign.center,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: TextStyle(fontSize: 10, color: fg.withValues(alpha: 0.75))),
            ),
        ]);
      }),
    );
  }
}
