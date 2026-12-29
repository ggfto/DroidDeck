import 'package:droiddeck/core/core.dart';
import 'package:droiddeck/src/services/signalr_service.dart';
import 'package:droiddeck/src/stream_deck/buttons/button_expressions.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  group('resolveVariablesFromSources', () {
    test('interpola variaveis customizadas, integracoes, sistema e horario', () {
      final result = resolveVariablesFromSources(
        r'Placar $(placar) · $(obs.scene) · CPU $(cpu) · $(time) · $(naoExiste)',
        customVars: {'placar': '42'},
        obs: {'currentScene': 'Gaming', 'recording': true},
        stats: SystemStats(cpuUsage: 37.6, ramUsage: 55, gpuUsage: 12),
        now: DateTime(2026, 5, 10, 9, 7, 3),
      );
      expect(result, r'Placar 42 · Gaming · CPU 38% · 09:07 · $(naoExiste)');
    });

    test('suporta prefixo var. e integracoes Slack/Teams/Streamlabs', () {
      final result = resolveVariablesFromSources(
        r'$(var.modo) | $(teams.muted) | $(slack.dnd) | $(streamlabs.scene)',
        customVars: {'modo': 'Foco'},
        teams: {'muted': true},
        slack: {'dnd': false},
        streamlabs: {'currentScene': 'Live'},
      );
      expect(result, 'Foco | true | false | Live');
    });
  });

  group('evaluateFeedbacksFromSources', () {
    test('retorna primeira regra satisfeita por prioridade', () {
      const rules = [
        ButtonFeedback(source: 'obs.recording', condition: 'true', activeColor: '#FF0000', activeLabel: 'REC'),
        ButtonFeedback(source: 'obs.scene', condition: 'eq', value: 'Intro', activeColor: '#00FF00'),
        ButtonFeedback(source: 'var.nota', condition: 'contains', value: 'urgente', activeColor: '#FFA000'),
      ];

      final m1 = evaluateFeedbacksFromSources(rules, obs: {'recording': true, 'currentScene': 'Intro'});
      expect(m1?.activeLabel, 'REC');

      final m2 = evaluateFeedbacksFromSources(rules, obs: {'recording': false, 'currentScene': 'Intro'});
      expect(m2?.activeColor, '#00FF00');

      final m3 = evaluateFeedbacksFromSources(
        rules,
        obs: {'recording': false, 'currentScene': 'Outro'},
        customVars: {'nota': 'Entrega URGENTE hoje'},
      );
      expect(m3?.activeColor, '#FFA000');

      final m4 = evaluateFeedbacksFromSources(rules, obs: {'recording': false, 'currentScene': 'Outro'});
      expect(m4, isNull);
    });

    test('condicoes false e neq funcionam corretamente', () {
      const rules = [
        ButtonFeedback(source: 'teams.muted', condition: 'false', activeLabel: 'MIC ON'),
        ButtonFeedback(source: 'obs.scene', condition: 'neq', value: 'BRB', activeLabel: 'ATIVO'),
      ];
      expect(
        evaluateFeedbacksFromSources(rules, teams: {'muted': false})?.activeLabel,
        'MIC ON',
      );
      expect(
        evaluateFeedbacksFromSources(rules, teams: {'muted': true}, obs: {'currentScene': 'Main'})?.activeLabel,
        'ATIVO',
      );
    });
  });

  group('DeckButton steps & feedbacks serialization', () {
    test('roundtrip preserva steps e feedbacks e copyWith mantem ambos', () {
      final original = DeckButton(
        id: 'b1',
        row: 0,
        column: 1,
        label: 'Ciclo',
        steps: [
          ButtonStep(
            label: 'Passo 1',
            backgroundColor: '#112233',
            action: DeckAction(type: 'obs', parameters: {'operation': 'setScene', 'scene': 'A'}),
          ),
          ButtonStep(
            label: 'Passo 2',
            action: DeckAction(type: 'obs', parameters: {'operation': 'setScene', 'scene': 'B'}),
          ),
        ],
        feedbacks: const [
          ButtonFeedback(
            source: 'obs.recording',
            condition: 'true',
            activeColor: '#B71C1C',
            activeLabel: 'REC',
          ),
        ],
      );

      final roundtrip = DeckButton.fromJson(original.toJson());
      expect(roundtrip.steps?.length, 2);
      expect(roundtrip.steps?[0].label, 'Passo 1');
      expect(roundtrip.steps?[0].action?.parameters['scene'], 'A');
      expect(roundtrip.feedbacks?.length, 1);
      expect(roundtrip.feedbacks?[0].activeLabel, 'REC');

      final moved = roundtrip.copyWith(row: 2, column: 3);
      expect(moved.steps?.length, 2);
      expect(moved.feedbacks?.length, 1);
    });
  });
}
