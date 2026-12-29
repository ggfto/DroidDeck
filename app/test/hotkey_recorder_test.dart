import 'package:droiddeck/core/core.dart';
import 'package:droiddeck/src/services/signalr_service.dart';
import 'package:droiddeck/src/stream_deck/actions/hotkey_recorder.dart';
import 'package:droiddeck/src/stream_deck/widgets/dial_deck_button.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:get_it/get_it.dart';

void main() {
  group('formatRecordedHotkey', () {
    test('formata combinacoes com Ctrl, Shift, Alt e Win', () {
      expect(
        formatRecordedHotkey(LogicalKeyboardKey.keyM, ctrl: true, shift: true),
        '^+M',
      );
      expect(
        formatRecordedHotkey(LogicalKeyboardKey.tab, alt: true),
        '%{TAB}',
      );
      expect(
        formatRecordedHotkey(LogicalKeyboardKey.arrowLeft, meta: true),
        '#{LEFT}',
      );
      expect(
        formatRecordedHotkey(LogicalKeyboardKey.f5),
        '{F5}',
      );
      expect(
        formatRecordedHotkey(LogicalKeyboardKey.enter, ctrl: true),
        '^{ENTER}',
      );
    });

    test('ignora modificador pressionado sozinho', () {
      expect(formatRecordedHotkey(LogicalKeyboardKey.controlLeft, ctrl: true), isNull);
      expect(formatRecordedHotkey(LogicalKeyboardKey.shiftRight, shift: true), isNull);
      expect(formatRecordedHotkey(LogicalKeyboardKey.altLeft, alt: true), isNull);
      expect(formatRecordedHotkey(LogicalKeyboardKey.metaLeft, meta: true), isNull);
    });
  });

  group('DialDeckButton', () {
    testWidgets('renderiza dial de variavel com valor ao vivo do SignalR', (tester) async {
      final signalR = SignalRService();
      signalR.seedState('ReceiveVariablesState', {
        'values': {'zoom': '45'},
      });
      GetIt.I.registerSingleton<SignalRService>(signalR);
      addTearDown(GetIt.I.reset);

      var tapped = false;
      final btn = DeckButton(
        id: 'd1',
        row: 0,
        column: 0,
        label: 'Zoom',
        dynamicType: 'dial',
        dynamicParameters: const {
          'target': 'variable',
          'variable': 'zoom',
          'step': '5',
          'min': '0',
          'max': '100',
        },
      );

      await tester.pumpWidget(
        MaterialApp(
          home: Scaffold(
            body: SizedBox(
              width: 140,
              height: 140,
              child: DialDeckButton(
                button: btn,
                onTap: () => tapped = true,
                onLongPress: () {},
                interactive: false,
              ),
            ),
          ),
        ),
      );
      await tester.pump();

      expect(find.text('45'), findsOneWidget);
      expect(find.text('Zoom'), findsOneWidget);

      await tester.tap(find.byType(DialDeckButton));
      expect(tapped, isTrue);
    });
  });
}
