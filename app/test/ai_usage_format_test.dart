import 'package:droiddeck/src/stream_deck/widgets/info_deck_button.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  test('compactCount abrevia em português', () {
    expect(compactCount(950), '950');
    expect(compactCount(1234), '1,2 mil');
    expect(compactCount(186000000), '186 mi');
    expect(compactCount(1087064877), '1,1 bi');
    expect(compactCount(2000000), '2 mi');
  });

  test('aiProviderName nomeia cada ferramenta e cai no Claude', () {
    expect(aiProviderName('claude'), 'Claude');
    expect(aiProviderName('codex'), 'Codex');
    expect(aiProviderName('opencode'), 'OpenCode');
    expect(aiProviderName('agy'), 'Antigravity');
    expect(aiProviderName('litellm'), 'LiteLLM');
    expect(aiProviderName('freellmapi'), 'FreeLLMAPI');
    expect(aiProviderName(null), 'Claude');
    expect(aiProviderName('outra'), 'Claude');
  });

  test('freePercent é o complemento do usado, sem passar de 100 nem abaixo de zero', () {
    expect(freePercent(17), 83);
    expect(freePercent(0), 100);
    expect(freePercent(100), 0);
    expect(freePercent(135), 0);
  });

  test('nowPlayingTapToggles só sem outra ação de mídia no toque', () {
    bool t(String? action, String? cmd, [Map<String, String> p = const {}]) =>
        nowPlayingTapToggles('now_playing', action, cmd, p);
    expect(t(null, null), isTrue);
    expect(t('none', null), isTrue);
    expect(t('media', 'pause'), isTrue);
    expect(t('media', 'play'), isTrue);
    expect(t('media', 'playpause'), isTrue);
    expect(t('media', 'next'), isFalse);
    expect(t('open_app', null), isFalse);
    expect(t(null, null, {'tapToggle': 'false'}), isFalse);
    expect(nowPlayingTapToggles('weather', null, null, const {}), isFalse);
  });

  test('resetLabel mostra só a hora hoje e o dia nos outros', () {
    final now = DateTime(2026, 10, 20, 15);
    expect(resetLabel(DateTime(2026, 10, 20, 17, 39, 59, 900), now: now), '17:40');
    expect(resetLabel(DateTime(2026, 10, 26, 10), now: now), 'seg 10:00');
  });

  test('WeekPace compara o uso com o ritmo que fecha a semana em 100%', () {
    final resets = DateTime(2026, 10, 26, 10);
    // Metade da semana passada.
    final mid = resets.subtract(const Duration(days: 3, hours: 12));
    final ok = WeekPace.of(50, resets, now: mid)!;
    expect(ok.expected, closeTo(50, 0.01));
    expect(ok.status, PaceStatus.onTrack);
    expect(WeekPace.of(70, resets, now: mid)!.status, PaceStatus.high);
    expect(WeekPace.of(30, resets, now: mid)!.status, PaceStatus.low);
    expect(WeekPace.of(30, resets, now: mid)!.projected, closeTo(60, 0.01));
    // Começo da semana: ainda sem projeção.
    expect(WeekPace.of(2, resets, now: resets.subtract(const Duration(days: 6, hours: 23))), isNull);
  });
}
