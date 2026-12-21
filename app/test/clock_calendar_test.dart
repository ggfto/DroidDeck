import 'dart:math' as math;

import 'package:droiddeck/core/core.dart';
import 'package:droiddeck/src/services/signalr_service.dart';
import 'package:droiddeck/src/stream_deck/widgets/info_deck_button.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:get_it/get_it.dart';

void main() {
  group('clockTimeLabel', () {
    test('24 horas com zero à esquerda, sem segundos por padrão', () {
      expect(clockTimeLabel(DateTime(2026, 12, 18, 9, 5, 7)), '09:05');
      expect(clockTimeLabel(DateTime(2026, 12, 18, 23, 59, 7), seconds: true), '23:59:07');
    });

    test('12 horas: meia-noite e meio-dia são 12, com AM/PM', () {
      expect(clockTimeLabel(DateTime(2026, 12, 18, 0, 30), h24: false), '12:30 AM');
      expect(clockTimeLabel(DateTime(2026, 12, 18, 12, 30), h24: false), '12:30 PM');
      expect(clockTimeLabel(DateTime(2026, 12, 18, 13, 5), h24: false), '1:05 PM');
      expect(clockTimeLabel(DateTime(2026, 12, 18, 9, 5, 7), h24: false, seconds: true),
          '9:05:07 AM');
    });
  });

  group('clockDateLabel', () {
    // 18 de dezembro de 2026 é uma sexta-feira.
    final day = DateTime(2026, 12, 18);

    test('curto (padrão) é o de sempre: dia da semana e dia/mês', () {
      expect(clockDateLabel(day), 'sex, 18/12');
      expect(clockDateLabel(day, 'short'), 'sex, 18/12');
      expect(clockDateLabel(day, 'desconhecido'), 'sex, 18/12');
    });

    test('com ano acrescenta o ano ao curto', () {
      expect(clockDateLabel(day, 'year'), 'sex, 18/12/2026');
    });

    test('por extenso escreve dia da semana, dia, mês e ano', () {
      expect(clockDateLabel(day, 'long'), 'sexta-feira, 18 de dezembro de 2026');
      expect(monthYearLabel(day), 'dezembro de 2026');
    });
  });

  group('analogAngles', () {
    test('meia-noite em ponto: todos os ponteiros no topo', () {
      final a = analogAngles(DateTime(2026, 12, 18, 0, 0, 0), showSeconds: true);
      expect(a.hour, closeTo(0, 1e-9));
      expect(a.minute, closeTo(0, 1e-9));
      expect(a.second, closeTo(0, 1e-9));
    });

    test('15h30: hora no meio entre 3 e 4, minuto em 6', () {
      final a = analogAngles(DateTime(2026, 12, 18, 15, 30));
      expect(a.hour, closeTo(3.5 * math.pi / 6, 1e-9));
      expect(a.minute, closeTo(math.pi, 1e-9));
      expect(a.second, isNull);
    });

    test('o ponteiro dos segundos anda com os segundos (e só quando pedido)', () {
      expect(analogAngles(DateTime(2026, 12, 18, 0, 0, 30), showSeconds: true).second,
          closeTo(math.pi, 1e-9));
      expect(analogAngles(DateTime(2026, 12, 18, 0, 0, 30)).second, isNull);
    });
  });

  group('monthGridDays', () {
    test('dezembro de 2026 começa na terça', () {
      // Segunda primeiro: a grade abre na segunda 30/11, dia 1 na segunda casa.
      final monday = monthGridDays(2026, 12);
      expect(monday.length, 42);
      expect(monday.first, DateTime(2026, 11, 30));
      expect(monday[1], DateTime(2026, 12, 1));
      expect(monday.last, DateTime(2027, 1, 10));

      // Domingo primeiro: abre no domingo anterior, 29/11.
      final sunday = monthGridDays(2026, 12, sundayFirst: true);
      expect(sunday.first, DateTime(2026, 11, 29));
      expect(sunday.last, DateTime(2027, 1, 9));
    });

    test('mês que começa na segunda abre no dia 1', () {
      // 1º de fevereiro de 2021 foi uma segunda-feira.
      final days = monthGridDays(2021, 2);
      expect(days.first, DateTime(2021, 2, 1));
      expect(days.first.weekday, DateTime.monday);
    });

    test('mês de 31 dias que estoura a quinta semana usa as 6', () {
      // Maio de 2021: dia 1 no sábado; a grade abre em 26/04 e fecha em 06/06.
      final days = monthGridDays(2021, 5);
      expect(days.first, DateTime(2021, 4, 26));
      expect(days.last, DateTime(2021, 6, 6));
      // Todo o mês está dentro da grade, em ordem.
      for (var i = 1; i < days.length; i++) {
        expect(days[i], days[i - 1].add(const Duration(days: 1)));
      }
    });
  });

  test('monthFitsGrid só libera a grade em botão grande o bastante', () {
    expect(monthFitsGrid(160, 140), isTrue);
    expect(monthFitsGrid(312, 312), isTrue);
    expect(monthFitsGrid(159, 200), isFalse);
    expect(monthFitsGrid(200, 139), isFalse);
    expect(monthFitsGrid(96, 96), isFalse);
  });

  group('na tela', () {
    Widget button(String type, Map<String, String> params, double w, double h) => MaterialApp(
          theme: ThemeData(
            colorScheme: const ColorScheme.dark(primary: Color(0xFFFDD400)),
          ),
          home: Scaffold(
            body: Center(
              child: SizedBox(
                width: w,
                height: h,
                child: InfoDeckButton(
                  button: DeckButton(
                      id: 'b', row: 0, column: 0, dynamicType: type, dynamicParameters: params),
                  onTap: () {},
                  onLongPress: () {},
                ),
              ),
            ),
          ),
        );

    // Sem pumpAndSettle: o relógio e o calendário têm timer periódico, que
    // nunca "assenta". O botão sai da tela no fim de cada teste para cancelar
    // o timer (senão o teste termina com timer pendente).
    Future<void> pump(WidgetTester tester, Widget w) async {
      await tester.pumpWidget(w);
      await tester.pump();
      expect(tester.takeException(), isNull);
    }

    Future<void> finish(WidgetTester tester) => tester.pumpWidget(const SizedBox());

    testWidgets('relógio analógico desenha o mostrador sem estourar', (tester) async {
      await pump(
          tester,
          button('clock', {'style': 'analog', 'showSeconds': 'true'}, 96, 96));
      expect(find.byType(CustomPaint), findsWidgets);
      await finish(tester);
    });

    testWidgets('calendário do mês desenha a grade no botão grande', (tester) async {
      final now = DateTime.now();
      await pump(tester, button('month_calendar', const {}, 200, 200));
      expect(find.text(monthYearLabel(now)), findsOneWidget);
      expect(find.text('${now.day}'), findsWidgets);
      await finish(tester);
    });

    testWidgets('calendário do mês no botão pequeno mostra o dia grande', (tester) async {
      final now = DateTime.now();
      await pump(tester, button('month_calendar', const {}, 96, 96));
      expect(find.text('${now.day}'), findsOneWidget);
      expect(find.text(monthYearLabel(now)), findsOneWidget);
      await finish(tester);
    });

    testWidgets('grade no tamanho-limite não estoura', (tester) async {
      await pump(tester, button('month_calendar', {'weekStart': 'sunday'}, 160, 140));
      await finish(tester);
    });
  });

  group('progresso do tempo', () {
    test('fração de cada período', () {
      expect(timeProgressFraction(DateTime(2026, 12, 18, 12), 'day'), closeTo(0.5, 1e-9));
      // Segunda, 14/12/2026, começa a semana; quarta ao meio-dia é 2,5 de 7 dias.
      expect(timeProgressFraction(DateTime(2026, 12, 16, 12), 'week'), closeTo(2.5 / 7, 1e-9));
      expect(timeProgressFraction(DateTime(2026, 12, 16), 'month'), closeTo(15 / 31, 1e-9));
      expect(timeProgressFraction(DateTime(2027, 1, 1), 'year'), closeTo(0, 1e-9));
      expect(timeProgressFraction(DateTime(2026, 12, 18, 12), null), closeTo(0.5, 1e-9));
    });

    test('porcentagem com uma casa nos valores pequenos', () {
      // Sem o '%': quem desenha acrescenta.
      expect(timeProgressPercent(0.4234), '42');
      expect(timeProgressPercent(0.04234), '4,2');
      expect(timeProgressPercent(0), '0,0');
    });

    test('o que falta', () {
      expect(timeRemainingLabel(DateTime(2026, 12, 18, 10, 24), 'day'), '13 h 36 min');
      expect(timeRemainingLabel(DateTime(2026, 12, 18, 10, 24), 'month'), '13 dias restantes');
      expect(timeRemainingLabel(DateTime(2026, 12, 18, 23, 50), 'day'), '10 min');
      expect(timePeriodLabel('month'), 'Mês');
      expect(timePeriodLabel(null), 'Dia');
    });

    testWidgets('progresso do ano desenha sem estourar', (tester) async {
      await tester.pumpWidget(MaterialApp(
        theme: ThemeData(colorScheme: const ColorScheme.dark(primary: Color(0xFFFDD400))),
        home: Scaffold(
          body: Center(
            child: SizedBox(
              width: 96,
              height: 96,
              child: InfoDeckButton(
                button: DeckButton(
                    id: 'tp',
                    row: 0,
                    column: 0,
                    dynamicType: 'time_progress',
                    dynamicParameters: const {'period': 'year'}),
                onTap: () {},
                onLongPress: () {},
              ),
            ),
          ),
        ),
      ));
      await tester.pump();
      expect(tester.takeException(), isNull);
      expect(find.byType(LinearProgressIndicator), findsOneWidget);
      expect(find.textContaining('%'), findsOneWidget);
      await tester.pumpWidget(const SizedBox());
    });
  });

  group('agenda de eventos', () {
    test('calendarEventDateLabel: hoje é "hoje · hora", o resto é dia da semana e hora', () {
      final now = DateTime(2026, 12, 18, 10); // sexta-feira
      expect(calendarEventDateLabel(DateTime(2026, 12, 18, 17, 40), now: now), 'hoje · 17:40');
      expect(calendarEventDateLabel(DateTime(2026, 12, 19, 9, 0), now: now), 'sábado · 09:00');
      // Outro ano ganha o ano no fim.
      expect(calendarEventDateLabel(DateTime(2027, 1, 2, 9, 0), now: now), 'sábado · 09:00 2027');
    });

    test('monthAbbrLabel abrevia o mês', () {
      expect(monthAbbrLabel(DateTime(2026, 12, 18)), 'dez');
      expect(monthAbbrLabel(DateTime(2026, 1, 18)), 'jan');
    });

    test('calendarIsRoomy e calendarRowsFit medem o botão', () {
      expect(calendarIsRoomy(340, 340), isTrue);
      expect(calendarIsRoomy(96, 96), isFalse);
      expect(calendarIsRoomy(200, 159), isFalse);
      expect(calendarRowsFit(96, roomy: false), 2);
      expect(calendarRowsFit(340, roomy: true), greaterThanOrEqualTo(6));
      expect(calendarRowsFit(48, roomy: false), 1);
      // Estreito empilha duas linhas por evento: a conta é outra.
      expect(calendarRowsFit(80, roomy: false, stacked: true), 2);
      expect(calendarRowsFit(96, roomy: false, stacked: true), 2);
    });

    // A agenda lê o estado que o PC manda (ReceiveInfoState), semeado aqui
    // como o hub semearia ao conectar.
    Widget agendaButton(List<DateTime> events, List<String> summaries, double w, double h,
        {String type = 'calendar', Map<String, String> params = const {}}) {
      final sr = SignalRService();
      GetIt.I.registerSingleton<SignalRService>(sr);
      sr.seedState('ReceiveInfoState', {
        'b1': {
          'rows': [
            for (var i = 0; i < events.length; i++)
              {'key': 'event', 'text': summaries[i], 'resetsAt': events[i].toIso8601String()},
          ],
        },
      });
      addTearDown(GetIt.I.reset);
      return MaterialApp(
        theme: ThemeData(colorScheme: const ColorScheme.dark(primary: Color(0xFFFDD400))),
        home: Scaffold(
          body: Center(
            child: SizedBox(
              width: w,
              height: h,
              child: InfoDeckButton(
                button: DeckButton(
                    id: 'b1', row: 0, column: 0, dynamicType: type, dynamicParameters: params),
                onTap: () {},
                onLongPress: () {},
              ),
            ),
          ),
        ),
      );
    }

    testWidgets('botão estreito: resumo em cima, data embaixo', (tester) async {
      final now = DateTime.now();
      final at = DateTime(now.year, now.month, now.day, 17, 40);
      await tester.pumpWidget(agendaButton([at], ['Reunião'], 80, 80));
      await tester.pump();
      expect(tester.takeException(), isNull);
      expect(find.text('Reunião'), findsOneWidget);
      expect(find.text(calendarEventDateLabel(at)), findsOneWidget);
      await tester.pumpWidget(const SizedBox());
    });

    testWidgets('botão largo e baixo: hora à esquerda, resumo ao lado', (tester) async {
      final now = DateTime.now();
      final at = DateTime(now.year, now.month, now.day, 17, 40);
      await tester.pumpWidget(agendaButton([at], ['Reunião'], 200, 96));
      await tester.pump();
      expect(tester.takeException(), isNull);
      expect(find.text('Reunião'), findsOneWidget);
      expect(find.text(resetLabel(at)), findsOneWidget);
      await tester.pumpWidget(const SizedBox());
    });

    test('monthEventDays junta os dias com evento e ignora linha sem data', () {
      final days = monthEventDays([
        {'resetsAt': '2026-12-18T17:40:00'},
        {'resetsAt': '2026-12-18T19:00:00'}, // mesmo dia: conta uma vez
        {'resetsAt': '2026-12-19T12:00:00Z'},
        {'resetsAt': ''},
        {'text': 'sem data'},
      ]);
      expect(days, {'2026-12-18', '2026-12-19'});
      expect(dayKey(DateTime(2026, 1, 5)), '2026-01-05');
    });

    testWidgets('botão grande: bloco de data e data por extenso', (tester) async {
      final now = DateTime.now();
      final today = DateTime(now.year, now.month, now.day, 17, 40);
      final tomorrow = today.add(const Duration(days: 1));
      await tester.pumpWidget(
          agendaButton([today, tomorrow], ['Reunião', 'Dentista'], 340, 340));
      await tester.pump();
      expect(tester.takeException(), isNull);
      expect(find.text('Reunião'), findsOneWidget);
      expect(find.text('Dentista'), findsOneWidget);
      expect(find.text('${today.day}'), findsOneWidget);
      expect(find.text(monthAbbrLabel(today)), findsWidgets);
      expect(find.text(calendarEventDateLabel(today)), findsOneWidget);
      expect(find.text(calendarEventDateLabel(tomorrow)), findsOneWidget);
      await tester.pumpWidget(const SizedBox());
    });

    testWidgets('calendário do mês com ICS marca os dias com evento', (tester) async {
      final now = DateTime.now();
      final today = DateTime(now.year, now.month, now.day, 17, 40);
      final tomorrow = today.add(const Duration(days: 1));
      await tester.pumpWidget(agendaButton(
        [today, tomorrow],
        ['Reunião', 'Dentista'],
        340,
        340,
        type: 'month_calendar',
        params: const {'url': 'https://exemplo.com/agenda.ics'},
      ));
      await tester.pump();
      expect(tester.takeException(), isNull);
      // Um pontinho de 4px por dia com evento (hoje e amanhã).
      final dots = find.byWidgetPredicate(
        (w) =>
            w is Container &&
            w.constraints?.minWidth == 4 &&
            w.decoration is BoxDecoration &&
            (w.decoration as BoxDecoration).shape == BoxShape.circle,
      );
      expect(dots, findsNWidgets(2));
      await tester.pumpWidget(const SizedBox());
    });

    testWidgets('relógio mundial mostra cidade e hora de cada fuso', (tester) async {
      final sr = SignalRService();
      GetIt.I.registerSingleton<SignalRService>(sr);
      addTearDown(GetIt.I.reset);
      final now = DateTime.now();
      String dayKeyOf(DateTime d) =>
          '${d.year}-${d.month.toString().padLeft(2, '0')}-${d.day.toString().padLeft(2, '0')}';
      sr.seedState('ReceiveInfoState', {
        'b1': {
          'rows': [
            {
              'key': 'America/Sao_Paulo',
              'text': '09:41',
              'sub': dayKeyOf(now),
            },
            {
              'key': 'Asia/Tokyo',
              'text': '21:41',
              'sub': dayKeyOf(now.add(const Duration(days: 1))),
            },
          ],
        },
      });
      await tester.pumpWidget(MaterialApp(
        theme: ThemeData(colorScheme: const ColorScheme.dark(primary: Color(0xFFFDD400))),
        home: Scaffold(
          body: Center(
            child: SizedBox(
              width: 200,
              height: 200,
              child: InfoDeckButton(
                button: DeckButton(
                    id: 'b1',
                    row: 0,
                    column: 0,
                    dynamicType: 'world_clock',
                    dynamicParameters: const {}),
                onTap: () {},
                onLongPress: () {},
              ),
            ),
          ),
        ),
      ));
      await tester.pump();
      expect(tester.takeException(), isNull);
      expect(find.text('São Paulo'), findsOneWidget);
      expect(find.text('Tóquio'), findsOneWidget);
      expect(find.text('09:41'), findsOneWidget);
      expect(find.text('amanhã'), findsOneWidget);
      await tester.pumpWidget(const SizedBox());
    });

    test('helpers dos tipos novos', () {
      expect(worldClockCityLabel('Asia/Tokyo'), 'Tóquio');
      expect(worldClockCityLabel('Foo/Bar_Baz'), 'Bar Baz');
      expect(plainDuration(const Duration(hours: 3, minutes: 12)), '3 h 12 min');
      expect(plainDuration(const Duration(minutes: 45)), '45 min');
      // Lua nova conhecida em 06/01/2000 18:14 UTC; ~14,77 dias depois, cheia.
      expect(moonPhaseFraction(DateTime.utc(2000, 1, 6, 18, 14)), closeTo(0, 0.01));
      expect(moonPhaseFraction(DateTime.utc(2000, 1, 21, 12, 30)), closeTo(0.5, 0.02));
    });

    testWidgets('previsão de 7 dias mostra mínima e máxima de cada dia', (tester) async {
      final sr = SignalRService();
      GetIt.I.registerSingleton<SignalRService>(sr);
      addTearDown(GetIt.I.reset);
      final now = DateTime.now();
      final today = DateTime(now.year, now.month, now.day);
      // O PC manda meio-dia UTC de cada dia (o app converte sem trocar o dia).
      Map<String, Object?> row(DateTime day, int code, double min, double max) => {
            'key': 'day',
            'code': code,
            'min': min,
            'max': max,
            'resetsAt': DateTime.utc(day.year, day.month, day.day, 12).toIso8601String(),
          };
      sr.seedState('ReceiveInfoState', {
        'b1': {
          'rows': [
            row(today, 0, 18, 29),
            row(today.add(const Duration(days: 1)), 61, 17, 26),
            row(today.add(const Duration(days: 2)), 3, 19, 28),
          ],
        },
      });
      await tester.pumpWidget(MaterialApp(
        theme: ThemeData(colorScheme: const ColorScheme.dark(primary: Color(0xFFFDD400))),
        home: Scaffold(
          body: Center(
            child: SizedBox(
              width: 200,
              height: 200,
              child: InfoDeckButton(
                button: DeckButton(
                    id: 'b1',
                    row: 0,
                    column: 0,
                    dynamicType: 'forecast',
                    dynamicParameters: const {'city': 'Uberlândia'}),
                onTap: () {},
                onLongPress: () {},
              ),
            ),
          ),
        ),
      ));
      await tester.pump();
      expect(tester.takeException(), isNull);
      expect(find.text('29°'), findsOneWidget);
      expect(find.text('18°'), findsOneWidget);
      expect(find.text('26°'), findsOneWidget);
      const weekdays = ['seg', 'ter', 'qua', 'qui', 'sex', 'sáb', 'dom'];
      expect(find.text(weekdays[today.weekday - 1]), findsOneWidget);
      await tester.pumpWidget(const SizedBox());
    });
  });
}
