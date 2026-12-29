import 'package:flutter/foundation.dart' show kIsWeb;
import 'package:flutter/services.dart' show MissingPluginException, PlatformException;
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:shared_preferences/shared_preferences.dart';

/// Armazena chaves de API fora do texto puro no celular (Android Keystore / iOS Keychain)
/// usando flutter_secure_storage. Na Web (onde não existe keystore nativo) e em testes
/// unitários sem canal nativo, cai de forma transparente para SharedPreferences.
class SecureKeyStore {
  SecureKeyStore._();

  static const _currentKey = 'dd_api_key_current';
  static String _pcKey(String pcId) => 'dd_api_key_pc_$pcId';

  static const _storage = FlutterSecureStorage(
    aOptions: AndroidOptions(encryptedSharedPreferences: true),
    iOptions: IOSOptions(accessibility: KeychainAccessibility.first_unlock),
  );

  // Cache em memoria evita bater no keystore a cada leitura e suporta testes sem canal nativo.
  static final Map<String, String> _memory = {};
  static bool _nativeDisabled = false;

  static bool get _useNative => !kIsWeb && !_nativeDisabled;

  static Future<String?> read(String key) async {
    if (_memory.containsKey(key)) return _memory[key];
    if (_useNative) {
      try {
        final v = await _storage.read(key: key);
        if (v != null && v.isNotEmpty) {
          _memory[key] = v;
          return v;
        }
        return null;
      } on MissingPluginException {
        _nativeDisabled = true;
      } on PlatformException {
        _nativeDisabled = true;
      } catch (_) {}
    }
    final prefs = await SharedPreferences.getInstance();
    final v = prefs.getString(key);
    if (v != null && v.isNotEmpty) _memory[key] = v;
    return v;
  }

  static Future<void> write(String key, String? value) async {
    if (value == null || value.isEmpty) {
      await delete(key);
      return;
    }
    _memory[key] = value;
    if (_useNative) {
      try {
        await _storage.write(key: key, value: value);
        return;
      } on MissingPluginException {
        _nativeDisabled = true;
      } on PlatformException {
        _nativeDisabled = true;
      } catch (_) {}
    }
    final prefs = await SharedPreferences.getInstance();
    await prefs.setString(key, value);
  }

  static Future<void> delete(String key) async {
    _memory.remove(key);
    if (_useNative) {
      try {
        await _storage.delete(key: key);
      } on MissingPluginException {
        _nativeDisabled = true;
      } on PlatformException {
        _nativeDisabled = true;
      } catch (_) {}
    }
    final prefs = await SharedPreferences.getInstance();
    await prefs.remove(key);
  }

  static Future<String?> readCurrentApiKey() => read(_currentKey);
  static Future<void> writeCurrentApiKey(String? key) => write(_currentKey, key);
  static Future<void> deleteCurrentApiKey() => delete(_currentKey);

  static Future<String?> readPcKey(String pcId) => read(_pcKey(pcId));
  static Future<void> writePcKey(String pcId, String? key) => write(_pcKey(pcId), key);
  static Future<void> deletePcKey(String pcId) => delete(_pcKey(pcId));

  /// Limpa cache em memoria (uso em testes unitarios).
  static void resetForTests() {
    _memory.clear();
  }
}
