import 'package:droiddeck/src/services/update_service.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  test('isNewerVersion compara major.minor.patch numericamente', () {
    expect(isNewerVersion('1.16.0', '1.15.0'), isTrue);
    expect(isNewerVersion('2.0.0', '1.99.99'), isTrue);
    expect(isNewerVersion('1.15.1', '1.15.0'), isTrue);
    expect(isNewerVersion('1.15.0', '1.15.0'), isFalse);
    expect(isNewerVersion('1.9.0', '1.15.0'), isFalse);
    expect(isNewerVersion('v1.16.0', '1.15.0'), isTrue);
    expect(isNewerVersion('1.16.0+42', '1.15.9+7'), isTrue);
    expect(isNewerVersion('1.15.0', '1.15.0+99'), isFalse);
  });
}
