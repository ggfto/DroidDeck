import 'dart:io';
import 'dart:typed_data';

import 'webcam_transport.dart';

class _IoWebcamTransport implements WebcamTransport {
  WebSocket? _ws;

  @override
  bool get isConnected => _ws != null && _ws!.readyState == WebSocket.open;

  @override
  bool get isInsecureBrowserContext => false;

  @override
  Future<Uint8List?> captureWebVideoFrame({
    int maxWidth = 1280,
    double quality = 0.7,
  }) async =>
      null;

  @override
  Future<bool> connect(Uri wsUri, {String? apiKey}) async {
    await close();
    try {
      final headers = <String, dynamic>{};
      if (apiKey != null && apiKey.isNotEmpty) {
        headers['X-API-KEY'] = apiKey;
      }
      _ws = await WebSocket.connect(wsUri.toString(), headers: headers)
          .timeout(const Duration(seconds: 4));
      _ws!.pingInterval = const Duration(seconds: 15);
      _ws!.listen((_) {}, onError: (_) => _ws = null, onDone: () => _ws = null);
      return true;
    } catch (_) {
      _ws = null;
      return false;
    }
  }

  @override
  void sendFrame(Uint8List bytes) {
    final ws = _ws;
    if (ws == null || ws.readyState != WebSocket.open) return;
    try {
      ws.add(bytes);
    } catch (_) {
      _ws = null;
    }
  }

  @override
  Future<void> close() async {
    final ws = _ws;
    _ws = null;
    if (ws != null) {
      try {
        await ws.close();
      } catch (_) {}
    }
  }
}

WebcamTransport createWebcamTransport() => _IoWebcamTransport();
