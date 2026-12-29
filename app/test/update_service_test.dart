import 'package:droiddeck/src/services/update_service.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  test('isNewerVersion compara major.minor.patch e pre-release numericamente', () {
    expect(isNewerVersion('1.16.0', '1.15.0'), isTrue);
    expect(isNewerVersion('2.0.0', '1.99.99'), isTrue);
    expect(isNewerVersion('1.15.1', '1.15.0'), isTrue);
    expect(isNewerVersion('1.15.0', '1.15.0'), isFalse);
    expect(isNewerVersion('1.9.0', '1.15.0'), isFalse);
    expect(isNewerVersion('v1.16.0', '1.15.0'), isTrue);
    expect(isNewerVersion('1.16.0+42', '1.15.9+7'), isTrue);
    expect(isNewerVersion('1.15.0', '1.15.0+99'), isFalse);
    expect(isNewerVersion('1.23.0', '1.23.0-beta.1'), isTrue);
    expect(isNewerVersion('1.23.0-beta.1', '1.23.0'), isFalse);
  });

  test('GithubReleaseInfo escolhe ABI preferida com fallback para DroidDeck.apk e captura SHA256SUMS', () {
    final json = {
      'tag_name': 'v1.23.0',
      'body': 'Novidades da 1.23.0',
      'html_url': 'https://github.com/ggfto/DroidDeck/releases/tag/v1.23.0',
      'assets': [
        {
          'name': 'DroidDeck.apk',
          'browser_download_url': 'https://example.com/DroidDeck.apk',
          'size': 25 * 1024 * 1024,
        },
        {
          'name': 'DroidDeck-arm64-v8a.apk',
          'browser_download_url': 'https://example.com/DroidDeck-arm64-v8a.apk',
          'size': 18 * 1024 * 1024,
        },
        {
          'name': 'SHA256SUMS.txt',
          'browser_download_url': 'https://example.com/SHA256SUMS.txt',
        },
      ],
    };

    final arm = GithubReleaseInfo.fromGithubJson(json, preferredAbi: 'arm64-v8a')!;
    expect(arm.apkFileName, 'DroidDeck-arm64-v8a.apk');
    expect(arm.checksumAssetUrl, 'https://example.com/SHA256SUMS.txt');
    expect(arm.releaseNotes, 'Novidades da 1.23.0');

    final fallback = GithubReleaseInfo.fromGithubJson(json, preferredAbi: 'x86_64')!;
    expect(fallback.apkFileName, 'DroidDeck.apk');
  });

  test('parseSha256FromChecksums extrai hash correspondente ao arquivo', () {
    const hashA = '0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef';
    const hashB = 'fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210';
    const body = '$hashA  DroidDeck-Setup.exe\n$hashB *dist/DroidDeck.apk\n';

    expect(UpdateService.parseSha256FromChecksums(body, 'DroidDeck.apk'), hashB);
    expect(UpdateService.parseSha256FromChecksums(body, 'DroidDeck-Setup.exe'), hashA);
    expect(UpdateService.parseSha256FromChecksums(body, 'inexistente.apk'), isNull);
  });
}
