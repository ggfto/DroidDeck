import 'package:droiddeck/src/connection/constants.dart';
import 'package:droiddeck/src/connection/pc_store.dart';
import 'package:droiddeck/src/connection/pinned_http.dart';
import 'package:droiddeck/src/connection/secure_key_store.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:shared_preferences/shared_preferences.dart';

void main() {
  setUp(() {
    SecureKeyStore.resetForTests();
    PcStore.currentId = null;
    PinnedTls.setActivePin();
  });

  test('PcStore migra chave legada de SharedPreferences para SecureKeyStore e limpa texto puro',
      () async {
    SharedPreferences.setMockInitialValues({
      Constants.ipAddrKey: '192.168.1.50',
      Constants.portKey: '4787',
      Constants.apiKeyKey: 'chave-super-secreta',
    });

    final list = await PcStore.load();
    expect(list, hasLength(1));
    expect(list.first.apiKey, 'chave-super-secreta');

    final prefs = await SharedPreferences.getInstance();
    // Chave legada removida do texto puro e fora do JSON de PCs.
    expect(prefs.getString(Constants.apiKeyKey), isNull);
    expect(prefs.getString('pcs'), isNot(contains('chave-super-secreta')));
    expect(await SecureKeyStore.readPcKey(list.first.id), 'chave-super-secreta');
  });

  test('SavedPc usa https:// quando tem httpsPort e certFingerprint', () async {
    SharedPreferences.setMockInitialValues({});
    final fp = 'A' * 64;
    final pc = await PcStore.upsert(
      ip: '192.168.1.99',
      port: '4787',
      apiKey: 'tok-1',
      httpsPort: '4788',
      certFingerprint: fp,
    );

    expect(pc.usesHttps, isTrue);
    expect(pc.baseUrl, 'https://192.168.1.99:4788');

    // Upgrade de um PC ja salvo em HTTP preserva id/nome e promove para HTTPS pinado.
    final legacy = await PcStore.upsert(
      ip: '192.168.1.77',
      port: '4787',
      apiKey: 'master-key',
      name: 'PC Trabalho',
    );
    expect(legacy.usesHttps, isFalse);

    final upgraded = await PcStore.upsert(
      ip: legacy.ip,
      port: legacy.port,
      apiKey: 'device-key-77',
      name: legacy.name,
      httpsPort: '4788',
      certFingerprint: fp,
    );
    expect(upgraded.id, legacy.id);
    expect(upgraded.name, 'PC Trabalho');
    expect(upgraded.usesHttps, isTrue);
    expect(upgraded.baseUrl, 'https://192.168.1.77:4788');
    expect(await SecureKeyStore.readPcKey(upgraded.id), 'device-key-77');
  });

  test('PinnedTls.matchesPin valida host e SHA-256 exatos e rejeita divergências', () {
    const fp = '0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF';
    const fpColon = '01:23:45:67:89:ab:cd:ef:01:23:45:67:89:ab:cd:ef:01:23:45:67:89:ab:cd:ef:01:23:45:67:89:ab:cd:ef';

    expect(
      PinnedTls.matchesPin(
        host: '192.168.1.50',
        certSha256Hex: fp,
        expectedHost: '192.168.1.50',
        expectedFingerprint: fpColon,
      ),
      isTrue,
    );
    expect(
      PinnedTls.matchesPin(
        host: '192.168.1.51',
        certSha256Hex: fp,
        expectedHost: '192.168.1.50',
        expectedFingerprint: fp,
      ),
      isFalse,
    );
    expect(
      PinnedTls.matchesPin(
        host: '192.168.1.50',
        certSha256Hex: 'F' * 64,
        expectedHost: '192.168.1.50',
        expectedFingerprint: fp,
      ),
      isFalse,
    );
    expect(
      PinnedTls.matchesPin(
        host: '192.168.1.50',
        certSha256Hex: 'short',
        expectedHost: '192.168.1.50',
        expectedFingerprint: 'short',
      ),
      isFalse,
    );
  });
}
