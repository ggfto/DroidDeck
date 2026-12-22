import 'dart:typed_data';

import 'webcam_transport_stub.dart'
    if (dart.library.io) 'webcam_transport_io.dart' as impl;

/// Transporte binário de baixa latência (WebSocket no mobile/desktop, no-op na Web).
abstract class WebcamTransport {
  bool get isConnected;
  Future<bool> connect(Uri wsUri, {String? apiKey});
  void sendFrame(Uint8List bytes);
  Future<void> close();

  factory WebcamTransport() => impl.createWebcamTransport();
}
