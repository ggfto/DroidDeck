import 'update_abi_stub.dart' if (dart.library.io) 'update_abi_io.dart';

/// ABI atual no Android (`arm64-v8a`, `armeabi-v7a`, `x86_64`), ou `null` na web/iOS.
String? get currentAndroidAbi => currentAndroidAbiImpl;

/// Verdadeiro somente no Android (onde o instalador nativo de APK existe).
bool get isAndroidPlatform => isAndroidPlatformImpl;

/// Calcula o hash SHA-256 (hex minúsculo) de um arquivo em disco via streaming.
Future<String?> computeFileSha256(String path) => computeFileSha256Impl(path);
