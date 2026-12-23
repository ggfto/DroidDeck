import 'package:camera/camera.dart';
import 'package:droiddeck/core/core.dart';
import 'package:flutter/material.dart';

import '../buttons/colors.dart';
import 'phone_camera_controller.dart';

/// Tipo de botão câmera do celular (dynamicType): tocar no ícone liga a
/// transmissão contínua (24-30 FPS via WebSocket binário `/api/webcam/ws` com
/// compressão YUV->JPEG nativa no Android) — o PC alimenta a câmera virtual e o
/// stream MJPEG. Criar o botão é coisa do configurador.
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
  PhoneCameraController get _ctrl => PhoneCameraController.instance;

  @override
  void initState() {
    super.initState();
    _ctrl.syncServerPrivacy();
  }

  @override
  Widget build(BuildContext context) {
    final label =
        (widget.button.label?.isNotEmpty ?? false) ? widget.button.label! : tr('Câmera do celular');
    final hasCustomAction = widget.button.action != null &&
        widget.button.action!.type.isNotEmpty &&
        widget.button.action!.type != 'none';
    return Watch((context) {
      _ctrl.syncServerPrivacy();
      final isOn = _ctrl.on.value;
      final paused = _ctrl.privacy.value;
      final fps = _ctrl.fps.value;
      final err = _ctrl.error.value;
      final camCount = _ctrl.cameraCount.value;
      _ctrl.revision.value; // acompanha troca/inicialização de câmera
      final cam = _ctrl.camera;
      final previewing = isOn && cam != null && cam.value.isInitialized;

      return DeckTile(
        color: parseHexColor(widget.button.backgroundColor),
        onTap: () {
          if (widget.interactive && isOn && !hasCustomAction) {
            _ctrl.togglePrivacy();
            return;
          }
          widget.onTap();
        },
        onLongPress: widget.onLongPress,
        child: Builder(builder: (context) {
          final fg = DeckTile.foregroundOf(context);
          return Stack(children: [
            Positioned.fill(
              child: previewing
                  ? ClipRRect(
                      borderRadius: BorderRadius.circular(6),
                      child: paused ? const PhoneCameraPrivacyShield() : CameraPreview(cam),
                    )
                  : Center(
                      child: Column(
                        mainAxisSize: MainAxisSize.min,
                        mainAxisAlignment: MainAxisAlignment.center,
                        children: [
                          Icon(Icons.videocam_outlined,
                              size: 26, color: fg.withValues(alpha: 0.85)),
                          if (err != null)
                            Padding(
                              padding: const EdgeInsets.only(top: 2),
                              child: Text(err,
                                  maxLines: 2,
                                  textAlign: TextAlign.center,
                                  overflow: TextOverflow.ellipsis,
                                  style: TextStyle(fontSize: 9.5, color: fg.withValues(alpha: 0.65))),
                            ),
                        ],
                      ),
                    ),
            ),
            // Troca de câmera (frontal/traseira) quando transmitindo e há mais de uma câmera.
            if (previewing && !paused && camCount > 1)
              Positioned(
                top: 5,
                left: 5,
                child: GestureDetector(
                  behavior: HitTestBehavior.opaque,
                  onTap: widget.interactive ? _ctrl.switchCamera : null,
                  child: Container(
                    padding: const EdgeInsets.all(5),
                    decoration: BoxDecoration(
                      shape: BoxShape.circle,
                      color: Colors.black.withValues(alpha: 0.45),
                    ),
                    child: const Icon(Icons.cameraswitch_outlined, size: 14, color: Colors.white),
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
                onTap: widget.interactive ? _ctrl.toggle : null,
                child: Container(
                  padding: const EdgeInsets.all(5),
                  decoration: BoxDecoration(
                    shape: BoxShape.circle,
                    color: isOn ? Colors.redAccent : fg.withValues(alpha: 0.18),
                  ),
                  child: Icon(isOn ? Icons.videocam : Icons.videocam_outlined,
                      size: 15, color: isOn ? Colors.white : fg),
                ),
              ),
            ),
            // Filtro de privacidade (pausa mostrando a logo do DroidDeck no PC).
            if (previewing)
              Positioned(
                bottom: 5,
                right: 5,
                child: GestureDetector(
                  behavior: HitTestBehavior.opaque,
                  onTap: widget.interactive ? _ctrl.togglePrivacy : null,
                  child: Container(
                    padding: const EdgeInsets.all(5),
                    decoration: BoxDecoration(
                      shape: BoxShape.circle,
                      color: paused
                          ? const Color(0xFFF5B301)
                          : Colors.black.withValues(alpha: 0.45),
                    ),
                    child: Icon(
                      paused ? Icons.visibility_off : Icons.visibility,
                      size: 14,
                      color: paused ? const Color(0xFF141820) : Colors.white,
                    ),
                  ),
                ),
              ),
            if (previewing && !paused && fps > 0)
              Positioned(
                bottom: 4,
                left: 6,
                child: Container(
                  padding: const EdgeInsets.symmetric(horizontal: 5, vertical: 1),
                  decoration: BoxDecoration(
                    color: Colors.black.withValues(alpha: 0.55),
                    borderRadius: BorderRadius.circular(4),
                  ),
                  child: Text(
                    '$fps fps',
                    style: const TextStyle(fontSize: 9, color: Colors.white, fontWeight: FontWeight.w600),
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
    });
  }
}

/// Cartão de privacidade exibido quando a câmera está pausada (reutilizado no botão e no popup).
class PhoneCameraPrivacyShield extends StatelessWidget {
  const PhoneCameraPrivacyShield({super.key});

  @override
  Widget build(BuildContext context) {
    return Container(
      color: const Color(0xFF141820),
      alignment: Alignment.center,
      child: Column(
        mainAxisSize: MainAxisSize.min,
        children: [
          SizedBox(
            width: 30,
            height: 30,
            child: GridView.count(
              crossAxisCount: 3,
              mainAxisSpacing: 3,
              crossAxisSpacing: 3,
              physics: const NeverScrollableScrollPhysics(),
              children: List.generate(
                9,
                (_) => Container(
                  decoration: BoxDecoration(
                    color: const Color(0xFFF5B301),
                    borderRadius: BorderRadius.circular(2),
                  ),
                ),
              ),
            ),
          ),
          const SizedBox(height: 5),
          const Text(
            'DroidDeck',
            maxLines: 1,
            overflow: TextOverflow.ellipsis,
            style: TextStyle(
              fontSize: 11,
              color: Colors.white,
              fontWeight: FontWeight.w700,
            ),
          ),
          const SizedBox(height: 1),
          Text(
            tr('Vídeo pausado'),
            maxLines: 1,
            overflow: TextOverflow.ellipsis,
            style: const TextStyle(
              fontSize: 9.5,
              color: Color(0xFFF5B301),
              fontWeight: FontWeight.w600,
            ),
          ),
        ],
      ),
    );
  }
}
