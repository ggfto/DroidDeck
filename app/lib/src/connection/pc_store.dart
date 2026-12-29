import 'dart:convert';

import 'package:droiddeck/src/connection/constants.dart';
import 'package:droiddeck/src/connection/pinned_http.dart';
import 'package:droiddeck/src/connection/secure_key_store.dart';
import 'package:flutter/foundation.dart' show kIsWeb;
import 'package:shared_preferences/shared_preferences.dart';

/// Um PC pareado com este celular.
class SavedPc {
  final String id;
  final String name;
  final String ip;
  final String port;
  final String? apiKey;
  final String? httpsPort;
  final String? certFingerprint;

  const SavedPc({
    required this.id,
    required this.name,
    required this.ip,
    required this.port,
    this.apiKey,
    this.httpsPort,
    this.certFingerprint,
  });

  bool get usesHttps =>
      !kIsWeb &&
      httpsPort != null &&
      httpsPort!.isNotEmpty &&
      certFingerprint != null &&
      certFingerprint!.isNotEmpty;

  String get baseUrl => usesHttps ? 'https://$ip:$httpsPort' : 'http://$ip:$port';

  SavedPc copyWith({
    String? name,
    String? apiKey,
    String? httpsPort,
    String? certFingerprint,
  }) =>
      SavedPc(
        id: id,
        name: name ?? this.name,
        ip: ip,
        port: port,
        apiKey: apiKey ?? this.apiKey,
        httpsPort: httpsPort ?? this.httpsPort,
        certFingerprint: certFingerprint ?? this.certFingerprint,
      );

  /// No mobile a chave fica no Keystore/Keychain ([SecureKeyStore]), nunca em texto puro no JSON.
  Map<String, dynamic> toJson({bool includeKey = false}) => {
        'id': id,
        'name': name,
        'ip': ip,
        'port': port,
        if (includeKey && apiKey != null) 'apiKey': apiKey,
        if (httpsPort != null && httpsPort!.isNotEmpty) 'httpsPort': httpsPort,
        if (certFingerprint != null && certFingerprint!.isNotEmpty)
          'certFingerprint': certFingerprint,
      };

  factory SavedPc.fromJson(Map<String, dynamic> j) => SavedPc(
        id: '${j['id']}',
        name: '${j['name'] ?? 'PC'}',
        ip: '${j['ip']}',
        port: '${j['port'] ?? Constants.defaultPort}',
        apiKey: j['apiKey'] as String?,
        httpsPort: j['httpsPort'] as String?,
        certFingerprint: j['certFingerprint'] as String?,
      );
}

/// PCs pareados e qual está em uso. As chaves de API ficam no armazenamento seguro do SO
/// ([SecureKeyStore]); dados não-sensíveis (IP, porta, nome, fingerprint) ficam em
/// SharedPreferences, e o cache do deck é separado por PC.
class PcStore {
  static const _listKey = 'pcs';
  static const _currentKey = 'pc_current';

  /// Id do PC em uso, carregado na abertura do app ([load]).
  static String? currentId;

  static Future<List<SavedPc>> load() async {
    final prefs = await SharedPreferences.getInstance();
    var list = _decode(prefs.getString(_listKey));
    var migrated = false;

    if (list.isEmpty) {
      // Versões antigas guardavam um PC só, direto nas chaves de conexão.
      final ip = prefs.getString(Constants.ipAddrKey);
      if (ip != null && ip.isNotEmpty) {
        final legacyKey =
            await SecureKeyStore.readCurrentApiKey() ?? prefs.getString(Constants.apiKeyKey);
        final pc = SavedPc(
          id: _newId(),
          name: 'PC',
          ip: ip.contains(':') ? ip.substring(0, ip.indexOf(':')) : ip,
          port: prefs.getString(Constants.portKey) ?? Constants.defaultPort,
          apiKey: legacyKey,
        );
        if (legacyKey != null && legacyKey.isNotEmpty) {
          await SecureKeyStore.writePcKey(pc.id, legacyKey);
          await SecureKeyStore.writeCurrentApiKey(legacyKey);
          if (!kIsWeb) await prefs.remove(Constants.apiKeyKey);
        }
        list = [pc];
        await prefs.setString(_listKey, _encode(list));
        await prefs.setString(_currentKey, pc.id);
        // O deck guardado passa a ser o deste PC.
        for (final key in ['deck_cache', 'deck_last_profile']) {
          final v = prefs.getString(key);
          if (v != null) await prefs.setString(scoped(key, pc.id), v);
        }
      }
    } else {
      // Migra chaves que ainda estavam em texto puro no JSON para o SecureKeyStore.
      final hydrated = <SavedPc>[];
      for (final pc in list) {
        String? key = await SecureKeyStore.readPcKey(pc.id);
        if ((key == null || key.isEmpty) && pc.apiKey != null && pc.apiKey!.isNotEmpty) {
          key = pc.apiKey;
          await SecureKeyStore.writePcKey(pc.id, key);
          migrated = true;
        } else if (pc.apiKey != null && pc.apiKey!.isNotEmpty && !kIsWeb) {
          migrated = true;
        }
        hydrated.add(pc.copyWith(apiKey: key));
      }
      list = hydrated;
      if (migrated) {
        await _save(list);
      }
      if (!kIsWeb) {
        final plainCurrent = prefs.getString(Constants.apiKeyKey);
        if (plainCurrent != null && plainCurrent.isNotEmpty) {
          final existingSecure = await SecureKeyStore.readCurrentApiKey();
          if (existingSecure == null || existingSecure.isEmpty) {
            await SecureKeyStore.writeCurrentApiKey(plainCurrent);
          }
          await prefs.remove(Constants.apiKeyKey);
        }
      }
    }

    currentId = prefs.getString(_currentKey) ?? (list.isNotEmpty ? list.first.id : null);
    return list;
  }

  static Future<SavedPc?> current() async {
    final list = await load();
    for (final pc in list) {
      if (pc.id == currentId) return pc;
    }
    return list.isEmpty ? null : list.first;
  }

  /// Guarda um PC (o mesmo IP e porta atualiza o existente) e o deixa em uso.
  static Future<SavedPc> upsert({
    required String ip,
    required String port,
    String? apiKey,
    String? name,
    String? httpsPort,
    String? certFingerprint,
  }) async {
    final list = await load();
    final index = list.indexWhere((p) => p.ip == ip && p.port == port);
    final SavedPc pc;
    if (index >= 0) {
      pc = SavedPc(
        id: list[index].id,
        name: name ?? list[index].name,
        ip: ip,
        port: port,
        apiKey: apiKey ?? list[index].apiKey,
        httpsPort: httpsPort ?? list[index].httpsPort,
        certFingerprint: certFingerprint ?? list[index].certFingerprint,
      );
      list[index] = pc;
    } else {
      pc = SavedPc(
        id: _newId(),
        name: name ?? ip,
        ip: ip,
        port: port,
        apiKey: apiKey,
        httpsPort: httpsPort,
        certFingerprint: certFingerprint,
      );
      list.add(pc);
    }
    if (pc.apiKey != null && pc.apiKey!.isNotEmpty) {
      await SecureKeyStore.writePcKey(pc.id, pc.apiKey);
    }
    await _save(list);
    await select(pc);
    return pc;
  }

  static Future<void> rename(String id, String name) async {
    final list = await load();
    await _save([for (final p in list) p.id == id ? p.copyWith(name: name) : p]);
  }

  static Future<void> remove(String id) async {
    final prefs = await SharedPreferences.getInstance();
    final list = (await load()).where((p) => p.id != id).toList();
    await SecureKeyStore.deletePcKey(id);
    await _save(list);
    await prefs.remove(scoped('deck_cache', id));
    await prefs.remove(scoped('deck_last_profile', id));
    if (currentId == id) {
      if (list.isNotEmpty) {
        await select(list.first);
      } else {
        currentId = null;
        PinnedTls.setActivePin();
        await prefs.remove(_currentKey);
        await prefs.remove(Constants.ipAddrKey);
        await prefs.remove(Constants.apiKeyKey);
        await SecureKeyStore.deleteCurrentApiKey();
      }
    }
  }

  /// Passa a usar este PC: grava nas chaves de conexão seguras e ativa o pinning TLS se houver.
  static Future<void> select(SavedPc pc) async {
    final prefs = await SharedPreferences.getInstance();
    currentId = pc.id;
    await prefs.setString(_currentKey, pc.id);
    await prefs.setString(Constants.ipAddrKey, pc.ip);
    await prefs.setString(Constants.portKey, pc.port);
    if (pc.apiKey != null && pc.apiKey!.isNotEmpty) {
      await SecureKeyStore.writePcKey(pc.id, pc.apiKey);
      await SecureKeyStore.writeCurrentApiKey(pc.apiKey);
    } else {
      await SecureKeyStore.deleteCurrentApiKey();
    }
    if (!kIsWeb) await prefs.remove(Constants.apiKeyKey);
    PinnedTls.setActivePin(
      host: pc.usesHttps ? pc.ip : null,
      fingerprintSha256: pc.usesHttps ? pc.certFingerprint : null,
    );
  }

  /// Chave de preferência separada por PC (cache do deck, último perfil).
  static String scoped(String key, [String? pcId]) {
    final id = pcId ?? currentId;
    return id == null ? key : '${key}_$id';
  }

  static Future<void> _save(List<SavedPc> list) async =>
      (await SharedPreferences.getInstance()).setString(_listKey, _encode(list));

  static String _encode(List<SavedPc> list) =>
      jsonEncode(list.map((p) => p.toJson(includeKey: kIsWeb)).toList());

  static List<SavedPc> _decode(String? raw) {
    if (raw == null || raw.isEmpty) return [];
    try {
      return (jsonDecode(raw) as List)
          .map((e) => SavedPc.fromJson(Map<String, dynamic>.from(e as Map)))
          .toList();
    } catch (_) {
      return [];
    }
  }

  static int _seq = 0;

  static String _newId() =>
      '${DateTime.now().microsecondsSinceEpoch.toRadixString(36)}${(_seq++).toRadixString(36)}';
}
