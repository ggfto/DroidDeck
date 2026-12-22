import 'dart:typed_data';

import 'webcam_transport.dart';

class _StubWebcamTransport implements WebcamTransport {
  @override
  bool get isConnected => false;

  @override
  Future<bool> connect(Uri wsUri, {String? apiKey}) async => false;

  @override
  void sendFrame(Uint8List bytes) {}

  @override
  Future<void> close() async {}
}

WebcamTransport createWebcamTransport() => _StubWebcamTransport();
