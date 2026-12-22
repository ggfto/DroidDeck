import 'dart:async';
import 'dart:js_interop';
import 'dart:typed_data';

import 'package:web/web.dart' as web;

import 'webcam_transport.dart';

class _WebWebcamTransport implements WebcamTransport {
  web.WebSocket? _ws;
  web.HTMLCanvasElement? _canvas;

  @override
  bool get isConnected => _ws != null && _ws!.readyState == web.WebSocket.OPEN;

  @override
  bool get isInsecureBrowserContext => !web.window.isSecureContext;

  @override
  Future<bool> connect(Uri wsUri, {String? apiKey}) async {
    await close();
    try {
      final ws = web.WebSocket(wsUri.toString());
      ws.binaryType = 'arraybuffer';
      final opened = Completer<bool>();

      ws.onopen = ((web.Event _) {
        if (!opened.isCompleted) opened.complete(true);
      }).toJS;
      ws.onerror = ((web.Event _) {
        if (!opened.isCompleted) opened.complete(false);
        if (identical(_ws, ws)) _ws = null;
      }).toJS;
      ws.onclose = ((web.CloseEvent _) {
        if (!opened.isCompleted) opened.complete(false);
        if (identical(_ws, ws)) _ws = null;
      }).toJS;

      final ok = await opened.future.timeout(
        const Duration(seconds: 4),
        onTimeout: () => false,
      );
      if (ok && ws.readyState == web.WebSocket.OPEN) {
        _ws = ws;
        return true;
      }
      try {
        ws.close();
      } catch (_) {}
      return false;
    } catch (_) {
      _ws = null;
      return false;
    }
  }

  @override
  void sendFrame(Uint8List bytes) {
    final ws = _ws;
    if (ws == null || ws.readyState != web.WebSocket.OPEN) return;
    // Evita acumular latência na fila do navegador se a rede engasgar.
    if (ws.bufferedAmount > 512 * 1024) return;
    try {
      ws.send(bytes.toJS);
    } catch (_) {
      _ws = null;
    }
  }

  @override
  Future<Uint8List?> captureWebVideoFrame({
    int maxWidth = 1280,
    double quality = 0.7,
  }) async {
    final video = _findActiveVideo();
    if (video == null) return null;

    final vw = video.videoWidth;
    final vh = video.videoHeight;
    if (vw <= 0 || vh <= 0) return null;

    final scale = vw > maxWidth ? maxWidth / vw : 1.0;
    final w = (vw * scale).round() & ~1;
    final h = (vh * scale).round() & ~1;
    if (w <= 0 || h <= 0) return null;

    final canvas = _canvas ??=
        web.document.createElement('canvas') as web.HTMLCanvasElement;
    if (canvas.width != w) canvas.width = w;
    if (canvas.height != h) canvas.height = h;

    final ctx = canvas.getContext('2d') as web.CanvasRenderingContext2D?;
    if (ctx == null) return null;
    ctx.drawImage(video, 0, 0, w.toDouble(), h.toDouble());

    final blobCompleter = Completer<web.Blob?>();
    canvas.toBlob(
      ((web.Blob? blob) {
        if (!blobCompleter.isCompleted) blobCompleter.complete(blob);
      }).toJS,
      'image/jpeg',
      quality.toJS,
    );
    final blob = await blobCompleter.future.timeout(
      const Duration(milliseconds: 500),
      onTimeout: () => null,
    );
    if (blob == null) return null;

    final buffer = await blob.arrayBuffer().toDart;
    return buffer.toDart.asUint8List();
  }

  web.HTMLVideoElement? _findActiveVideo() {
    final nodes = web.document.querySelectorAll('video');
    for (var i = 0; i < nodes.length; i++) {
      final node = nodes.item(i);
      if (node != null) {
        final v = node as web.HTMLVideoElement;
        if (v.readyState >= 2 && v.videoWidth > 0 && v.videoHeight > 0) {
          return v;
        }
      }
    }
    return null;
  }

  @override
  Future<void> close() async {
    final ws = _ws;
    _ws = null;
    if (ws != null) {
      try {
        ws.close();
      } catch (_) {}
    }
  }
}

WebcamTransport createWebcamTransport() => _WebWebcamTransport();
