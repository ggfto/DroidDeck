import 'dart:ffi' show Abi;
import 'dart:io';

import 'package:crypto/crypto.dart';

bool get isAndroidPlatformImpl => Platform.isAndroid;

String? get currentAndroidAbiImpl {
  if (!Platform.isAndroid) return null;
  final abi = Abi.current();
  if (abi == Abi.androidArm64) return 'arm64-v8a';
  if (abi == Abi.androidArm) return 'armeabi-v7a';
  if (abi == Abi.androidX64) return 'x86_64';
  return null;
}

Future<String?> computeFileSha256Impl(String path) async {
  final file = File(path);
  if (!await file.exists()) return null;
  final digest = await sha256.bind(file.openRead()).first;
  return digest.toString().toLowerCase();
}
