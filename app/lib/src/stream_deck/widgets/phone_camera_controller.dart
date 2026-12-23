import 'dart:async';

import 'package:camera/camera.dart';
import 'package:droiddeck/core/core.dart';
import 'package:droiddeck/src/services/signalr_service.dart';
import 'package:flutter/foundation.dart';
import 'package:flutter/services.dart';

import 'webcam_transport.dart';

/// Estado compartilhado da câmera do celular como webcam: permite controlar o mesmo
/// stream ao vivo tanto pelo botão [PhoneCameraDeckButton] quanto pela pasta popup
/// de câmera (sem encerrar o stream ao trocar de página/perfil).
class PhoneCameraController {
  PhoneCameraController._();
  static final PhoneCameraController instance = PhoneCameraController._();

  static const _channel = MethodChannel('droiddeck/webcam');
  static const _minFrameIntervalMs = 20;

  final WebcamTransport _transport = WebcamTransport();
  List<CameraDescription> _cameras = const [];
  int _cameraIndex = 0;
  CameraController? _cam;
  Timer? _fallbackTimer;
  bool _busy = false;
  bool _streamingNative = false;
  int _lastSentMs = 0;
  int _framesSent = 0;
  int _fpsWindowStartMs = 0;

  final on = signal<bool>(false);
  final privacy = signal<bool>(false);
  final fps = signal<int>(0);
  final error = signal<String?>(null);
  final cameraCount = signal<int>(0);
  final revision = signal<int>(0);

  CameraController? get camera => _cam;

  bool get isPreviewing => on.value && _cam != null && _cam!.value.isInitialized;

  DroidDeckClient get _client => Injector.get<DroidDeckClient>();

  SignalRService? get _signalR {
    try {
      return Injector.get<SignalRService>();
    } catch (_) {
      return null;
    }
  }

  /// Sincroniza o filtro de privacidade com o estado enviado pelo PC via SignalR.
  void syncServerPrivacy() {
    final sr = _signalR;
    if (sr == null) return;
    sr.listenState('ReceiveWebcamState');
    final serverPrivacy = sr.stateOf('ReceiveWebcamState')['privacy'];
    if (serverPrivacy is bool && serverPrivacy != privacy.value) {
      privacy.value = serverPrivacy;
      if (serverPrivacy) fps.value = 0;
    }
  }

  Future<void> toggle() async {
    if (on.value) {
      await stop();
    } else {
      await start();
    }
  }

  Future<void> switchCamera() async {
    if (!on.value || _cameras.length < 2) return;
    _cameraIndex = (_cameraIndex + 1) % _cameras.length;
    await _stopCameraOnly();
    await _startCamera(_cameras[_cameraIndex]);
  }

  Future<void> start() async {
    if (kIsWeb && _transport.isInsecureBrowserContext) {
      error.value = tr('No navegador, a câmera exige HTTPS ou o app Android.');
      return;
    }
    try {
      final cameras = await availableCameras();
      if (cameras.isEmpty) throw Exception('no camera');
      _cameras = cameras;
      cameraCount.value = cameras.length;
      _cameraIndex = cameras.indexWhere((c) => c.lensDirection == CameraLensDirection.back);
      if (_cameraIndex < 0) _cameraIndex = 0;

      await _transport.connect(_client.webcamWsUri(), apiKey: _client.apiKey);
      if (privacy.value) {
        await setPrivacy(false);
      }

      await _startCamera(_cameras[_cameraIndex]);
    } catch (_) {
      await stop();
      error.value = tr('Câmera indisponível');
    }
  }

  Future<void> _startCamera(CameraDescription camDesc) async {
    final controller = CameraController(
      camDesc,
      ResolutionPreset.high,
      enableAudio: false,
      imageFormatGroup: kIsWeb ? null : ImageFormatGroup.yuv420,
    );
    _cam = controller;
    await controller.initialize();

    fps.value = 0;
    _framesSent = 0;
    _fpsWindowStartMs = DateTime.now().millisecondsSinceEpoch;
    on.value = true;
    error.value = null;
    revision.value = revision.value + 1;

    if (!kIsWeb && defaultTargetPlatform == TargetPlatform.android) {
      try {
        _streamingNative = true;
        await controller.startImageStream((image) => _onStreamImage(image, camDesc));
        return;
      } catch (_) {
        _streamingNative = false;
      }
    }

    if (kIsWeb) {
      _fallbackTimer?.cancel();
      _fallbackTimer = Timer.periodic(
        const Duration(milliseconds: 33),
        (_) => _shootWebFrame(camDesc),
      );
      return;
    }

    _fallbackTimer?.cancel();
    _fallbackTimer = Timer.periodic(const Duration(milliseconds: 500), (_) => _shootFallback());
    _shootFallback();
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
    revision.value = revision.value + 1;
  }

  Future<void> stop() async {
    _fallbackTimer?.cancel();
    _fallbackTimer = null;
    on.value = false;
    fps.value = 0;
    await _stopCameraOnly();
    await _transport.close();
  }

  Future<void> setPrivacy(bool enabled) async {
    privacy.value = enabled;
    if (enabled) fps.value = 0;
    try {
      await _client.postJson('/api/webcam/privacy?enabled=$enabled');
    } catch (_) {}
  }

  Future<void> togglePrivacy() => setPrivacy(!privacy.value);

  void _onStreamImage(CameraImage image, CameraDescription camDesc) {
    if (!on.value || !_streamingNative || _busy || privacy.value) return;
    final nowMs = DateTime.now().millisecondsSinceEpoch;
    if (nowMs - _lastSentMs < _minFrameIntervalMs) return;
    if (image.planes.length < 3) return;

    _busy = true;
    _lastSentMs = nowMs;

    final yPlane = image.planes[0];
    final uPlane = image.planes[1];
    final vPlane = image.planes[2];
    _encodeAndSend(
      yBytes: yPlane.bytes,
      uBytes: uPlane.bytes,
      vBytes: vPlane.bytes,
      width: image.width,
      height: image.height,
      yRowStride: yPlane.bytesPerRow,
      uvRowStride: uPlane.bytesPerRow,
      uvPixelStride: uPlane.bytesPerPixel ?? 1,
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
      if (jpeg == null || jpeg.isEmpty || !on.value) return;

      if (!_transport.isConnected) {
        await _transport.connect(_client.webcamWsUri(), apiKey: _client.apiKey);
      }

      if (_transport.isConnected) {
        final deviceDeg = _deviceDegrees(_cam?.value.deviceOrientation);
        final isFront = camDesc.lensDirection == CameraLensDirection.front;
        final rotationDeg = isFront
            ? (camDesc.sensorOrientation + deviceDeg) % 360
            : (camDesc.sensorOrientation - deviceDeg + 360) % 360;
        final rotCode = (rotationDeg ~/ 90) & 0x03;
        final mirror = isFront ? 0x10 : 0x00;
        final packet = Uint8List(4 + jpeg.length);
        packet[0] = 0x44;
        packet[1] = 0x44;
        packet[2] = 0x57;
        packet[3] = rotCode | mirror;
        packet.setRange(4, packet.length, jpeg);
        _transport.sendFrame(packet);
      } else {
        await _client.postBytes('/api/webcam/frame', jpeg);
      }

      _tickFps();
    } catch (_) {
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

  Future<void> _shootWebFrame(CameraDescription camDesc) async {
    if (!on.value || _busy || privacy.value) return;
    _busy = true;
    try {
      final jpeg = await _transport.captureWebVideoFrame(maxWidth: 1280, quality: 0.68);
      if (jpeg == null || jpeg.isEmpty || !on.value || privacy.value) return;

      if (!_transport.isConnected) {
        await _transport.connect(_client.webcamWsUri(), apiKey: _client.apiKey);
      }

      if (_transport.isConnected) {
        final isFront = camDesc.lensDirection == CameraLensDirection.front;
        final packet = Uint8List(4 + jpeg.length);
        packet[0] = 0x44;
        packet[1] = 0x44;
        packet[2] = 0x57;
        packet[3] = isFront ? 0x10 : 0x00;
        packet.setRange(4, packet.length, jpeg);
        _transport.sendFrame(packet);
      } else {
        await _client.postBytes('/api/webcam/frame', jpeg);
      }

      _tickFps();
    } catch (_) {
    } finally {
      _busy = false;
    }
  }

  Future<void> _shootFallback() async {
    final controller = _cam;
    if (controller == null || _busy || privacy.value || !controller.value.isInitialized) return;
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

  void _tickFps() {
    _framesSent++;
    final nowMs = DateTime.now().millisecondsSinceEpoch;
    final elapsed = nowMs - _fpsWindowStartMs;
    if (elapsed >= 1000) {
      final nextFps = (_framesSent * 1000 / elapsed).round();
      _framesSent = 0;
      _fpsWindowStartMs = nowMs;
      if (nextFps != fps.value) {
        fps.value = nextFps;
      }
    }
  }
}
