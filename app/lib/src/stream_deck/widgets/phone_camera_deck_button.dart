import 'dart:async';

import 'package:camera/camera.dart';
import 'package:droiddeck/core/core.dart';
import 'package:droiddeck/src/services/signalr_service.dart';
import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';

import '../buttons/colors.dart';
import 'webcam_transport.dart';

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
  static const _channel = MethodChannel('droiddeck/webcam');
  static const _minFrameIntervalMs = 20; // evita aliasing com sensores 30Hz (33.3 ms)

  final WebcamTransport _transport = WebcamTransport();
  List<CameraDescription> _cameras = const [];
  int _cameraIndex = 0;
  CameraController? _cam;
  Timer? _fallbackTimer;
  bool _on = false;
  bool _busy = false;
  bool _streamingNative = false;
  int _lastSentMs = 0;
  int _framesSent = 0;
  int _fpsWindowStartMs = 0;
  int _fps = 0;
  bool _privacy = false;
  String? _error;

  DroidDeckClient get _client => Injector.get<DroidDeckClient>();

  SignalRService? get _signalR {
    try {
      return Injector.get<SignalRService>();
    } catch (_) {
      return null;
    }
  }

  @override
  void initState() {
    super.initState();
    _signalR?.listenState('ReceiveWebcamState');
  }

  @override
  void dispose() {
    _fallbackTimer?.cancel();
    _stopCameraOnly();
    _transport.close();
    super.dispose();
  }

  Future<void> _stopCameraOnly() async {
    final cam = _cam;
    _cam = null;
    _streamingNative = false;
    if (cam != null) {
      try {
        if (cam.value.isStreamingImages) {
          await cam.stopImageStream();
        }
      } catch (_) {}
      try {
        await cam.dispose();
      } catch (_) {}
    }
  }

  Future<void> _toggle() async {
    if (!widget.interactive) return;
    if (_on) {
      await _stop();
      return;
    }
    await _start();
  }

  Future<void> _switchCamera() async {
    if (!_on || _cameras.length < 2) return;
    _cameraIndex = (_cameraIndex + 1) % _cameras.length;
    await _stopCameraOnly();
    await _startCamera(_cameras[_cameraIndex]);
  }

  Future<void> _start() async {
    if (kIsWeb && _transport.isInsecureBrowserContext) {
      if (mounted) {
        setState(() => _error = tr('No navegador, a câmera exige HTTPS ou o app Android.'));
      }
      return;
    }
    try {
      final cameras = await availableCameras();
      if (cameras.isEmpty) throw Exception('no camera');
      _cameras = cameras;
      _cameraIndex = cameras.indexWhere((c) => c.lensDirection == CameraLensDirection.back);
      if (_cameraIndex < 0) _cameraIndex = 0;

      // Abre o WebSocket binário antes de ligar o stream de frames.
      await _transport.connect(_client.webcamWsUri(), apiKey: _client.apiKey);
      // Garante que a câmera começa ao vivo ao ligar.
      if (_privacy) {
        _setPrivacy(false);
      }

      await _startCamera(_cameras[_cameraIndex]);
    } catch (_) {
      await _stop();
      if (mounted) setState(() => _error = tr('Câmera indisponível'));
    }
  }

  Future<void> _startCamera(CameraDescription camDesc) async {
    final controller = CameraController(
      camDesc,
      ResolutionPreset.high, // 1280x720 (720p)
      enableAudio: false,
      imageFormatGroup: kIsWeb ? null : ImageFormatGroup.yuv420,
    );
    _cam = controller;
    await controller.initialize();
    if (!mounted) {
      await controller.dispose();
      _cam = null;
      return;
    }

    _fps = 0;
    _framesSent = 0;
    _fpsWindowStartMs = DateTime.now().millisecondsSinceEpoch;

    setState(() {
      _on = true;
      _error = null;
    });

    // Stream contínuo nativo no Android (YUV420 -> JPEG via libjpeg-turbo no MainActivity).
    if (!kIsWeb && defaultTargetPlatform == TargetPlatform.android) {
      try {
        _streamingNative = true;
        await controller.startImageStream((image) => _onStreamImage(image, camDesc));
        return;
      } catch (_) {
        _streamingNative = false;
      }
    }

    // Stream contínuo no navegador via <canvas> -> JPEG + WebSocket binário (~25-30 FPS).
    if (kIsWeb) {
      _fallbackTimer?.cancel();
      _fallbackTimer = Timer.periodic(
        const Duration(milliseconds: 33),
        (_) => _shootWebFrame(camDesc),
      );
      return;
    }

    // Fallback para plataformas sem startImageStream nativo.
    _fallbackTimer?.cancel();
    _fallbackTimer = Timer.periodic(const Duration(milliseconds: 500), (_) => _shootFallback());
    _shootFallback();
  }

  Future<void> _stop() async {
    _fallbackTimer?.cancel();
    _fallbackTimer = null;
    if (mounted) {
      setState(() {
        _on = false;
        _fps = 0;
      });
    }
    await _stopCameraOnly();
    await _transport.close();
  }

  Future<void> _setPrivacy(bool enabled) async {
    if (mounted) {
      setState(() {
        _privacy = enabled;
        if (enabled) _fps = 0;
      });
    } else {
      _privacy = enabled;
    }
    try {
      await _client.postJson('/api/webcam/privacy?enabled=$enabled');
    } catch (_) {}
  }

  Future<void> _togglePrivacy() => _setPrivacy(!_privacy);

  void _onStreamImage(CameraImage image, CameraDescription camDesc) {
    if (!_on || !_streamingNative || _busy || _privacy) return;
    final nowMs = DateTime.now().millisecondsSinceEpoch;
    if (nowMs - _lastSentMs < _minFrameIntervalMs) return;
    if (image.planes.length < 3) return;

    _busy = true;
    _lastSentMs = nowMs;

    final yPlane = image.planes[0];
    final uPlane = image.planes[1];
    final vPlane = image.planes[2];
    final width = image.width;
    final height = image.height;
    final yRowStride = yPlane.bytesPerRow;
    final uvRowStride = uPlane.bytesPerRow;
    final uvPixelStride = uPlane.bytesPerPixel ?? 1;

    _encodeAndSend(
      yBytes: yPlane.bytes,
      uBytes: uPlane.bytes,
      vBytes: vPlane.bytes,
      width: width,
      height: height,
      yRowStride: yRowStride,
      uvRowStride: uvRowStride,
      uvPixelStride: uvPixelStride,
      camDesc: camDesc,
    );
  }

  Future<void> _encodeAndSend({
    required Uint8List yBytes,
    required Uint8List uBytes,
    required Uint8List vBytes,
    required int width,
    required int height,
    required int yRowStride,
    required int uvRowStride,
    required int uvPixelStride,
    required CameraDescription camDesc,
  }) async {
    try {
      final jpeg = await _channel.invokeMethod<Uint8List>('yuv420ToJpeg', {
        'y': yBytes,
        'u': uBytes,
        'v': vBytes,
        'width': width,
        'height': height,
        'yRowStride': yRowStride,
        'uvRowStride': uvRowStride,
        'uvPixelStride': uvPixelStride,
        'quality': 68,
      });
      if (jpeg == null || jpeg.isEmpty || !_on) return;

      // Reconecta silenciosamente se o socket caiu.
      if (!_transport.isConnected) {
        await _transport.connect(_client.webcamWsUri(), apiKey: _client.apiKey);
      }

      if (_transport.isConnected) {
        // Fórmula oficial Android Camera2: combina sensorOrientation + orientação atual do aparelho
        // (retrato ou paisagem no suporte do deck).
        final deviceDeg = _deviceDegrees(_cam?.value.deviceOrientation);
        final isFront = camDesc.lensDirection == CameraLensDirection.front;
        final rotationDeg = isFront
            ? (camDesc.sensorOrientation + deviceDeg) % 360
            : (camDesc.sensorOrientation - deviceDeg + 360) % 360;
        final rotCode = (rotationDeg ~/ 90) & 0x03;
        final mirror = isFront ? 0x10 : 0x00;
        final packet = Uint8List(4 + jpeg.length);
        packet[0] = 0x44; // 'D'
        packet[1] = 0x44; // 'D'
        packet[2] = 0x57; // 'W'
        packet[3] = rotCode | mirror;
        packet.setRange(4, packet.length, jpeg);
        _transport.sendFrame(packet);
      } else {
        await _client.postBytes('/api/webcam/frame', jpeg);
      }

      _framesSent++;
      final nowMs = DateTime.now().millisecondsSinceEpoch;
      final elapsed = nowMs - _fpsWindowStartMs;
      if (elapsed >= 1000) {
        final nextFps = (_framesSent * 1000 / elapsed).round();
        _framesSent = 0;
        _fpsWindowStartMs = nowMs;
        if (mounted && nextFps != _fps) {
          setState(() => _fps = nextFps);
        }
      }
    } catch (_) {
      // Quadro perdido não interrompe o stream; o próximo entra no tick seguinte.
    } finally {
      _busy = false;
    }
  }

  static int _deviceDegrees(DeviceOrientation? o) => switch (o) {
        DeviceOrientation.landscapeLeft => 90,
        DeviceOrientation.portraitDown => 180,
        DeviceOrientation.landscapeRight => 270,
        _ => 0,
      };

  /// Stream contínuo no navegador: lê o `<video>` via `<canvas>` em JPEG e envia no WebSocket.
  Future<void> _shootWebFrame(CameraDescription camDesc) async {
    if (!_on || _busy || _privacy) return;
    _busy = true;
    try {
      final jpeg = await _transport.captureWebVideoFrame(maxWidth: 1280, quality: 0.68);
      if (jpeg == null || jpeg.isEmpty || !_on || _privacy) return;

      if (!_transport.isConnected) {
        await _transport.connect(_client.webcamWsUri(), apiKey: _client.apiKey);
      }

      if (_transport.isConnected) {
        final isFront = camDesc.lensDirection == CameraLensDirection.front;
        final packet = Uint8List(4 + jpeg.length);
        packet[0] = 0x44; // 'D'
        packet[1] = 0x44; // 'D'
        packet[2] = 0x57; // 'W'
        packet[3] = isFront ? 0x10 : 0x00;
        packet.setRange(4, packet.length, jpeg);
        _transport.sendFrame(packet);
      } else {
        await _client.postBytes('/api/webcam/frame', jpeg);
      }

      _framesSent++;
      final nowMs = DateTime.now().millisecondsSinceEpoch;
      final elapsed = nowMs - _fpsWindowStartMs;
      if (elapsed >= 1000) {
        final nextFps = (_framesSent * 1000 / elapsed).round();
        _framesSent = 0;
        _fpsWindowStartMs = nowMs;
        if (mounted && nextFps != _fps) {
          setState(() => _fps = nextFps);
        }
      }
    } catch (_) {
    } finally {
      _busy = false;
    }
  }

  /// Fallback quando startImageStream nativo não está disponível.
  Future<void> _shootFallback() async {
    final controller = _cam;
    if (controller == null || _busy || _privacy || !controller.value.isInitialized) return;
    _busy = true;
    try {
      final shot = await controller.takePicture();
      final bytes = await shot.readAsBytes();
      await _client.postBytes('/api/webcam/frame', bytes);
    } catch (_) {
    } finally {
      _busy = false;
    }
  }

  @override
  Widget build(BuildContext context) {
    final label =
        (widget.button.label?.isNotEmpty ?? false) ? widget.button.label! : tr('Câmera do celular');
    final hasCustomAction = widget.button.action != null &&
        widget.button.action!.type.isNotEmpty &&
        widget.button.action!.type != 'none';
    return Watch((context) {
      final serverPrivacy = _signalR?.stateOf('ReceiveWebcamState')['privacy'];
      if (serverPrivacy is bool && serverPrivacy != _privacy) {
        _privacy = serverPrivacy;
      }
      final paused = _privacy;
      return DeckTile(
        color: parseHexColor(widget.button.backgroundColor),
        onTap: () {
          if (widget.interactive && _on && !hasCustomAction) {
            _togglePrivacy();
            return;
          }
          widget.onTap();
        },
        onLongPress: widget.onLongPress,
        child: Builder(builder: (context) {
          final fg = DeckTile.foregroundOf(context);
          final cam = _cam;
          final previewing = _on && cam != null && cam.value.isInitialized;
          return Stack(children: [
            Positioned.fill(
              child: previewing
                  ? ClipRRect(
                      borderRadius: BorderRadius.circular(6),
                      child: paused ? _buildPrivacyShield() : CameraPreview(cam),
                    )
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
            // Troca de câmera (frontal/traseira) quando transmitindo e há mais de uma câmera.
            if (previewing && !paused && _cameras.length > 1)
              Positioned(
                top: 5,
                left: 5,
                child: GestureDetector(
                  behavior: HitTestBehavior.opaque,
                  onTap: widget.interactive ? _switchCamera : null,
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
            // Filtro de privacidade (pausa mostrando a logo do DroidDeck no PC).
            if (previewing)
              Positioned(
                bottom: 5,
                right: 5,
                child: GestureDetector(
                  behavior: HitTestBehavior.opaque,
                  onTap: widget.interactive ? _togglePrivacy : null,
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
            if (previewing && !paused && _fps > 0)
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
                    '$_fps fps',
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

  Widget _buildPrivacyShield() {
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
