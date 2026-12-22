import 'dart:typed_data';

import 'webcam_transport.dart';

class _StubWebcamTransport implements WebcamTransport {
  @override
  bool get isConnected => false;

  @override
  bool get isInsecureBrowserContext => false;

  @override
  Future<Uint8List?> captureWebVideoFrame({
    int maxWidth = 1280,
    double quality = 0.7,
  }) async =>
      null;

  @override
  Future<bool> connect(Uri wsUri, {String? apiKey}) async => false;

  @override
  void sendFrame(Uint8List bytes) {}

  @override
  Future<void> close() async {}
}

WebcamTransport createWebcamTransport() => _StubWebcamTransport();
