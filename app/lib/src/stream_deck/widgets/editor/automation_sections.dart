import 'package:droiddeck/core/core.dart';
import 'package:flutter/material.dart';

import '../../buttons/colors.dart';
import 'look_pickers.dart';

/// Seção "Passos em ciclo": transforma o botão num ciclo 1 → 2 → 3 → 1 (estilo Companion).
class StepsSection extends StatelessWidget {
  final List<ButtonStep> steps;
  final ValueChanged<List<ButtonStep>> onChanged;
  final Widget Function(String slot, String label, DeckAction? initial, ValueChanged<DeckAction?> onChanged)
      actionPicker;

  const StepsSection({
    super.key,
    required this.steps,
    required this.onChanged,
    required this.actionPicker,
  });

  void _update(int index, ButtonStep step) {
    final next = List<ButtonStep>.of(steps);
    next[index] = step;
    onChanged(next);
  }

  void _remove(int index) {
    final next = List<ButtonStep>.of(steps)..removeAt(index);
    onChanged(next);
  }

  void _add() {
    onChanged([...steps, ButtonStep(label: '${tr('Passo')} ${steps.length + 1}')]);
  }

  @override
  Widget build(BuildContext context) {
    final hint = TextStyle(fontSize: 12, color: Theme.of(context).colorScheme.onSurfaceVariant);
    return Card(
      margin: EdgeInsets.zero,
      child: ExpansionTile(
        initiallyExpanded: steps.isNotEmpty,
        shape: const Border(),
        leading: const Icon(Icons.repeat),
        title: Text(tr('Passos em ciclo')),
        subtitle: Text(
          steps.isEmpty
              ? tr('Opcional')
              : tr('{count} passos (1 → 2 → 3)', {'count': steps.length}),
          style: const TextStyle(fontSize: 12),
        ),
        childrenPadding: const EdgeInsets.fromLTRB(12, 0, 12, 12),
        children: [
          Text(
            tr('Cada toque executa a ação do passo atual e avança para o próximo em ciclo.'),
            style: hint,
          ),
          const SizedBox(height: 12),
          for (var i = 0; i < steps.length; i++) ...[
            _StepCard(
              key: ValueKey('step_${i}_${steps.length}'),
              index: i,
              step: steps[i],
              onChanged: (s) => _update(i, s),
              onRemove: () => _remove(i),
              actionPicker: (initial, cb) =>
                  actionPicker('step_$i', '${tr('Ação do passo')} ${i + 1}', initial, cb),
            ),
            const SizedBox(height: 8),
          ],
          Align(
            alignment: Alignment.centerLeft,
            child: OutlinedButton.icon(
              onPressed: _add,
              icon: const Icon(Icons.add),
              label: Text(tr('Adicionar passo')),
            ),
          ),
        ],
      ),
    );
  }
}

class _StepCard extends StatelessWidget {
  final int index;
  final ButtonStep step;
  final ValueChanged<ButtonStep> onChanged;
  final VoidCallback onRemove;
  final Widget Function(DeckAction? initial, ValueChanged<DeckAction?> onChanged) actionPicker;

  const _StepCard({
    super.key,
    required this.index,
    required this.step,
    required this.onChanged,
    required this.onRemove,
    required this.actionPicker,
  });

  @override
  Widget build(BuildContext context) {
    final bg = parseHexColor(step.backgroundColor);
    return Container(
      padding: const EdgeInsets.all(10),
      decoration: BoxDecoration(
        border: Border.all(color: Theme.of(context).dividerColor),
        borderRadius: BorderRadius.circular(8),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              Text('${tr('Passo')} ${index + 1}',
                  style: const TextStyle(fontWeight: FontWeight.bold)),
              const Spacer(),
              IconButton(
                icon: const Icon(Icons.delete_outline, size: 18),
                tooltip: tr('Remover passo'),
                onPressed: onRemove,
              ),
            ],
          ),
          TextFormField(
            initialValue: step.label ?? '',
            decoration: InputDecoration(
              labelText: tr('Rótulo do passo'),
              border: const OutlineInputBorder(),
              isDense: true,
            ),
            onChanged: (v) => onChanged(step.copyWith(label: v)),
          ),
          const SizedBox(height: 8),
          actionPicker(step.action, (a) => onChanged(step.copyWith(action: () => a))),
          const SizedBox(height: 8),
          Text(tr('Cor do passo'), style: const TextStyle(fontSize: 12)),
          const SizedBox(height: 4),
          ColorRow(
            selected: bg ?? ColorRow.palette.first,
            onSelect: (c) => onChanged(step.copyWith(backgroundColor: colorToHex(c))),
          ),
        ],
      ),
    );
  }
}

/// Seção "Feedbacks visuais": muda cor/rótulo do botão com base em qualquer estado ao vivo.
class FeedbacksSection extends StatelessWidget {
  final List<ButtonFeedback> feedbacks;
  final ValueChanged<List<ButtonFeedback>> onChanged;

  const FeedbacksSection({
    super.key,
    required this.feedbacks,
    required this.onChanged,
  });

  static const _commonSources = <(String, String)>[
    ('obs.recording', 'OBS · Gravando'),
    ('obs.streaming', 'OBS · Transmitindo'),
    ('obs.scene', 'OBS · Cena atual'),
    ('discord.mute', 'Discord · Mudo'),
    ('discord.deaf', 'Discord · Ensurdecido'),
    ('teams.muted', 'Teams · Mudo'),
    ('teams.cameraOn', 'Teams · Câmera ligada'),
    ('teams.handRaised', 'Teams · Mão levantada'),
    ('teams.inMeeting', 'Teams · Em reunião'),
    ('streamlabs.streaming', 'Streamlabs · No ar'),
    ('streamlabs.recording', 'Streamlabs · Gravando'),
    ('streamlabs.scene', 'Streamlabs · Cena atual'),
    ('slack.dnd', 'Slack · Não perturbe'),
  ];

  void _update(int index, ButtonFeedback fb) {
    final next = List<ButtonFeedback>.of(feedbacks);
    next[index] = fb;
    onChanged(next);
  }

  void _remove(int index) {
    final next = List<ButtonFeedback>.of(feedbacks)..removeAt(index);
    onChanged(next);
  }

  void _add() {
    onChanged([
      ...feedbacks,
      const ButtonFeedback(
        source: 'obs.recording',
        condition: 'true',
        activeColor: '#B71C1C',
      ),
    ]);
  }

  @override
  Widget build(BuildContext context) {
    final hint = TextStyle(fontSize: 12, color: Theme.of(context).colorScheme.onSurfaceVariant);
    return Card(
      margin: EdgeInsets.zero,
      child: ExpansionTile(
        initiallyExpanded: feedbacks.isNotEmpty,
        shape: const Border(),
        leading: const Icon(Icons.palette_outlined),
        title: Text(tr('Feedbacks visuais')),
        subtitle: Text(
          feedbacks.isEmpty
              ? tr('Opcional')
              : tr('{count} regras', {'count': feedbacks.length}),
          style: const TextStyle(fontSize: 12),
        ),
        childrenPadding: const EdgeInsets.fromLTRB(12, 0, 12, 12),
        children: [
          Text(
            tr(r'Pinta o botão ou troca o rótulo quando um estado ao vivo ou variável $(nome) satisfaz a condição.'),
            style: hint,
          ),
          const SizedBox(height: 12),
          for (var i = 0; i < feedbacks.length; i++) ...[
            _FeedbackCard(
              key: ValueKey('fb_${i}_${feedbacks.length}'),
              index: i,
              feedback: feedbacks[i],
              onChanged: (f) => _update(i, f),
              onRemove: () => _remove(i),
            ),
            const SizedBox(height: 8),
          ],
          Align(
            alignment: Alignment.centerLeft,
            child: OutlinedButton.icon(
              onPressed: _add,
              icon: const Icon(Icons.add),
              label: Text(tr('Adicionar feedback')),
            ),
          ),
        ],
      ),
    );
  }
}

class _FeedbackCard extends StatefulWidget {
  final int index;
  final ButtonFeedback feedback;
  final ValueChanged<ButtonFeedback> onChanged;
  final VoidCallback onRemove;

  const _FeedbackCard({
    super.key,
    required this.index,
    required this.feedback,
    required this.onChanged,
    required this.onRemove,
  });

  @override
  State<_FeedbackCard> createState() => _FeedbackCardState();
}

class _FeedbackCardState extends State<_FeedbackCard> {
  late final _sourceCtrl = TextEditingController(text: widget.feedback.source);

  @override
  void didUpdateWidget(covariant _FeedbackCard oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (widget.feedback.source != _sourceCtrl.text) {
      _sourceCtrl.text = widget.feedback.source;
    }
  }

  @override
  void dispose() {
    _sourceCtrl.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final feedback = widget.feedback;
    final needsValue = feedback.condition == 'eq' ||
        feedback.condition == 'neq' ||
        feedback.condition == 'contains';
    final color = parseHexColor(feedback.activeColor) ?? Colors.red[900]!;
    return Container(
      padding: const EdgeInsets.all(10),
      decoration: BoxDecoration(
        border: Border.all(color: Theme.of(context).dividerColor),
        borderRadius: BorderRadius.circular(8),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              Text('${tr('Regra')} ${widget.index + 1}',
                  style: const TextStyle(fontWeight: FontWeight.bold)),
              const Spacer(),
              IconButton(
                icon: const Icon(Icons.delete_outline, size: 18),
                tooltip: tr('Remover regra'),
                onPressed: widget.onRemove,
              ),
            ],
          ),
          TextField(
            controller: _sourceCtrl,
            decoration: InputDecoration(
              labelText: tr('Fonte ou variável'),
              hintText: 'obs.recording, teams.muted, var.placar',
              border: const OutlineInputBorder(),
              isDense: true,
            ),
            onChanged: (v) => widget.onChanged(feedback.copyWith(source: v)),
          ),
          const SizedBox(height: 6),
          Wrap(
            spacing: 6,
            runSpacing: 4,
            children: [
              for (final (src, lbl) in FeedbacksSection._commonSources)
                ActionChip(
                  label: Text(tr(lbl), style: const TextStyle(fontSize: 11)),
                  visualDensity: VisualDensity.compact,
                  onPressed: () {
                    _sourceCtrl.text = src;
                    widget.onChanged(feedback.copyWith(source: src));
                  },
                ),
            ],
          ),
          const SizedBox(height: 8),
          DropdownButtonFormField<String>(
            initialValue: const ['true', 'false', 'eq', 'neq', 'contains'].contains(feedback.condition)
                ? feedback.condition
                : 'true',
            decoration: InputDecoration(
              labelText: tr('Condição'),
              border: const OutlineInputBorder(),
              isDense: true,
            ),
            items: [
              DropdownMenuItem(value: 'true', child: Text(tr('É verdadeiro / ativo'))),
              DropdownMenuItem(value: 'false', child: Text(tr('É falso / inativo'))),
              DropdownMenuItem(value: 'eq', child: Text(tr('Igual a'))),
              DropdownMenuItem(value: 'neq', child: Text(tr('Diferente de'))),
              DropdownMenuItem(value: 'contains', child: Text(tr('Contém'))),
            ],
            onChanged: (v) => widget.onChanged(feedback.copyWith(condition: v ?? 'true')),
          ),
          if (needsValue) ...[
            const SizedBox(height: 8),
            TextFormField(
              initialValue: feedback.value ?? '',
              decoration: InputDecoration(
                labelText: tr('Valor esperado'),
                border: const OutlineInputBorder(),
                isDense: true,
              ),
              onChanged: (v) => widget.onChanged(feedback.copyWith(value: v)),
            ),
          ],
          const SizedBox(height: 8),
          TextFormField(
            initialValue: feedback.activeLabel ?? '',
            decoration: InputDecoration(
              labelText: tr('Rótulo quando ativo (opcional)'),
              border: const OutlineInputBorder(),
              isDense: true,
            ),
            onChanged: (v) => widget.onChanged(feedback.copyWith(activeLabel: v)),
          ),
          const SizedBox(height: 8),
          Text(tr('Cor quando satisfeito'), style: const TextStyle(fontSize: 12)),
          const SizedBox(height: 4),
          ColorRow(
            selected: color,
            onSelect: (c) => widget.onChanged(feedback.copyWith(activeColor: colorToHex(c))),
          ),
        ],
      ),
    );
  }
}
