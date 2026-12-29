/// No navegador, o TLS e o pinning são controlados pelo próprio browser.
class PinnedTls {
  PinnedTls._();

  static void setActivePin({String? host, String? fingerprintSha256}) {}

  static bool matchesPin({
    required String host,
    required String certSha256Hex,
    required String? expectedHost,
    required String? expectedFingerprint,
  }) =>
      false;
}
