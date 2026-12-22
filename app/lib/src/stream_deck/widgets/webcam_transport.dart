import 'dart:typed_data';

import 'webcam_transport_stub.dart'
    if (dart.library.io) 'webcam_transport_io.dart'
    if (dart.library.js_interop) 'webcam_transport_web.dart' as impl;

/// Transporte binário de baixa latência via WebSocket (mobile, desktop e navegador).
abstract class WebcamTransport {
  bool get isConnected;

  /// Verdadeiro no navegador quando a página está em HTTP fora de localhost (o browser
  /// bloqueia getUserMedia por segurança).
  bool get isInsecureBrowserContext => false;

  Future<bool> connect(Uri wsUri, {String? apiKey});
  void sendFrame(Uint8List bytes);

  /// No navegador, captura o frame atual do `<video>` ativo em JPEG via `<canvas>`.
  Future<Uint8List?> captureWebVideoFrame({
    int maxWidth = 1280,
    double quality = 0.7,
  }) async =>
      null;

  Future<void> close();

  factory WebcamTransport() => impl.createWebcamTransport();
}
