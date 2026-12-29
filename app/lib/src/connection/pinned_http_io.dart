import 'dart:io';

import 'package:crypto/crypto.dart';

/// Certificate pinning SHA-256 para a porta HTTPS autoassinada do PC na LAN.
///
/// Usa um [HttpOverrides] global leve que so aceita certificado autoassinado quando
/// (1) o host bate com o PC pareado ativo e (2) o SHA-256 do DER do certificado bate em
/// tempo constante com o fingerprint recebido no QR de pareamento. Isso cobre Dio,
/// SignalR e WebSocket da webcam (wss://) ao mesmo tempo sem enfraquecer TLS para nenhum
/// outro dominio.
class PinnedTls {
  PinnedTls._();

  static String? _host;
  static String? _fingerprint;
  static bool _installed = false;

  static String? _normalize(String? fp) {
    if (fp == null) return null;
    final clean = fp.replaceAll(':', '').trim().toUpperCase();
    return clean.length == 64 ? clean : null;
  }

  /// Define (ou limpa, passando null) o host + fingerprint SHA-256 pinados.
  static void setActivePin({String? host, String? fingerprintSha256}) {
    final normFp = _normalize(fingerprintSha256);
    final normHost = host?.trim().toLowerCase();
    if (normHost == null || normHost.isEmpty || normFp == null) {
      _host = null;
      _fingerprint = null;
      return;
    }
    _host = normHost;
    _fingerprint = normFp;
    if (!_installed) {
      _installed = true;
      HttpOverrides.global = _PinnedHttpOverrides(HttpOverrides.current);
    }
  }

  /// Compara host e fingerprint SHA-256 em tempo constante.
  static bool matchesPin({
    required String host,
    required String certSha256Hex,
    required String? expectedHost,
    required String? expectedFingerprint,
  }) {
    final normExpectedFp = _normalize(expectedFingerprint);
    final normActualFp = _normalize(certSha256Hex);
    if (expectedHost == null || normExpectedFp == null || normActualFp == null) return false;
    if (host.trim().toLowerCase() != expectedHost.trim().toLowerCase()) return false;
    return _constantTimeEquals(normActualFp, normExpectedFp);
  }

  static bool _constantTimeEquals(String a, String b) {
    if (a.length != b.length) return false;
    var diff = 0;
    for (var i = 0; i < a.length; i++) {
      diff |= a.codeUnitAt(i) ^ b.codeUnitAt(i);
    }
    return diff == 0;
  }

  static bool verifyCertificate(X509Certificate cert, String host) {
    final expectedHost = _host;
    final expectedFp = _fingerprint;
    if (expectedHost == null || expectedFp == null) return false;
    final actualFp = sha256.convert(cert.der).toString().toUpperCase();
    return matchesPin(
      host: host,
      certSha256Hex: actualFp,
      expectedHost: expectedHost,
      expectedFingerprint: expectedFp,
    );
  }
}

class _PinnedHttpOverrides extends HttpOverrides {
  final HttpOverrides? _previous;

  _PinnedHttpOverrides(this._previous);

  @override
  HttpClient createHttpClient(SecurityContext? context) {
    final client = _previous != null
        ? _previous.createHttpClient(context)
        : super.createHttpClient(context);
    client.badCertificateCallback =
        (X509Certificate cert, String host, int port) => PinnedTls.verifyCertificate(cert, host);
    return client;
  }
}
