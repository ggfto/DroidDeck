import 'package:json_annotation/json_annotation.dart';
import 'deck_action.dart';

part 'deck_button.g.dart';

@JsonSerializable()
class DeckButton {
  @JsonKey(name: 'id')
  final String id;

  @JsonKey(name: 'row')
  final int row;

  @JsonKey(name: 'column')
  final int column;

  @JsonKey(name: 'label')
  final String? label;

  @JsonKey(name: 'iconBase64')
  final String? iconBase64;

  @JsonKey(name: 'iconName')
  final String? iconName;

  @JsonKey(name: 'backgroundColor')
  final String? backgroundColor;

  /// Cor exibida quando o botão está "ativo" (toggle ligado: mute/discord).
  /// Se nulo, o runtime usa vermelho como padrão.
  @JsonKey(name: 'activeColor')
  final String? activeColor;

  @JsonKey(name: 'action')
  final DeckAction? action;

  @JsonKey(name: 'dynamicType')
  final String? dynamicType;

  /// Ação do toque longo. Sem ela, o toque longo abre o editor no celular.
  @JsonKey(name: 'longPressAction')
  final DeckAction? longPressAction;

  /// Ação do toque duplo. Com ela, o toque simples espera um instante para diferenciar.
  @JsonKey(name: 'doubleTapAction')
  final DeckAction? doubleTapAction;

  /// Alterna entre desligado e ligado a cada toque (estado guardado no PC).
  @JsonKey(name: 'toggle', defaultValue: false)
  final bool toggle;

  /// Com [toggle]: ação do toque quando ligado. Null = a mesma do toque.
  @JsonKey(name: 'activeAction')
  final DeckAction? activeAction;

  /// Rótulo e ícone quando o botão está ativo (pelo toggle ou pelo estado da ação).
  @JsonKey(name: 'activeLabel')
  final String? activeLabel;

  @JsonKey(name: 'activeIconName')
  final String? activeIconName;

  @JsonKey(name: 'activeIconBase64')
  final String? activeIconBase64;

  /// Parâmetros do botão de informação (cidade do clima, comando, URL...).
  @JsonKey(name: 'dynamicParameters')
  final Map<String, String>? dynamicParameters;

  /// Quantas casas o botão ocupa (botão grande: 2×1, 2×2...). A posição é a do canto
  /// superior esquerdo.
  @JsonKey(name: 'columnSpan', defaultValue: 1)
  final int columnSpan;

  @JsonKey(name: 'rowSpan', defaultValue: 1)
  final int rowSpan;

  /// Passos em ciclo (1 → 2 → 3 → 1). Cada toque executa o passo atual e avança.
  @JsonKey(name: 'steps')
  final List<ButtonStep>? steps;

  /// Regras visuais independentes da ação (pintam cor/rótulo/ícone a partir de qualquer estado).
  @JsonKey(name: 'feedbacks')
  final List<ButtonFeedback>? feedbacks;

  DeckButton({
    required this.id,
    required this.row,
    required this.column,
    this.label,
    this.iconBase64,
    this.iconName,
    this.backgroundColor,
    this.activeColor,
    this.action,
    this.dynamicType,
    this.longPressAction,
    this.doubleTapAction,
    this.toggle = false,
    this.activeAction,
    this.activeLabel,
    this.activeIconName,
    this.activeIconBase64,
    this.dynamicParameters,
    this.columnSpan = 1,
    this.rowSpan = 1,
    this.steps,
    this.feedbacks,
  });

  bool get hasActiveLook =>
      (activeLabel?.isNotEmpty ?? false) ||
      (activeIconName?.isNotEmpty ?? false) ||
      (activeIconBase64?.isNotEmpty ?? false);

  /// Cópia com campos trocados. Use isto em vez do construtor ao mexer num botão
  /// existente, senão campos novos (gestos...) se perdem no caminho.
  DeckButton copyWith({
    String? id,
    int? row,
    int? column,
    String? label,
    DeckAction? action,
    int? columnSpan,
    int? rowSpan,
  }) =>
      DeckButton(
        id: id ?? this.id,
        row: row ?? this.row,
        column: column ?? this.column,
        label: label ?? this.label,
        iconBase64: iconBase64,
        iconName: iconName,
        backgroundColor: backgroundColor,
        activeColor: activeColor,
        action: action ?? this.action,
        dynamicType: dynamicType,
        longPressAction: longPressAction,
        doubleTapAction: doubleTapAction,
        toggle: toggle,
        activeAction: activeAction,
        activeLabel: activeLabel,
        activeIconName: activeIconName,
        activeIconBase64: activeIconBase64,
        dynamicParameters: dynamicParameters,
        columnSpan: columnSpan ?? this.columnSpan,
        rowSpan: rowSpan ?? this.rowSpan,
        steps: steps,
        feedbacks: feedbacks,
      );

  /// Ação de um gesto: 'tap', 'longPress' ou 'doubleTap'.
  DeckAction? actionFor(String gesture) => switch (gesture) {
        'longPress' => longPressAction,
        'doubleTap' => doubleTapAction,
        _ => action,
      };

  factory DeckButton.fromJson(Map<String, dynamic> json) =>
      _$DeckButtonFromJson(json);

  Map<String, dynamic> toJson() => _$DeckButtonToJson(this);
}

/// Um passo de botão multi-passo (Steps: 1 → 2 → 3 → 1).
class ButtonStep {
  final String? label;
  final String? iconName;
  final String? iconBase64;
  final String? backgroundColor;
  final DeckAction? action;

  const ButtonStep({
    this.label,
    this.iconName,
    this.iconBase64,
    this.backgroundColor,
    this.action,
  });

  ButtonStep copyWith({
    String? label,
    String? iconName,
    String? iconBase64,
    String? backgroundColor,
    DeckAction? Function()? action,
  }) =>
      ButtonStep(
        label: label ?? this.label,
        iconName: iconName ?? this.iconName,
        iconBase64: iconBase64 ?? this.iconBase64,
        backgroundColor: backgroundColor ?? this.backgroundColor,
        action: action != null ? action() : this.action,
      );

  factory ButtonStep.fromJson(Map<String, dynamic> json) => ButtonStep(
        label: json['label'] as String?,
        iconName: json['iconName'] as String?,
        iconBase64: json['iconBase64'] as String?,
        backgroundColor: json['backgroundColor'] as String?,
        action: json['action'] == null
            ? null
            : DeckAction.fromJson(Map<String, dynamic>.from(json['action'] as Map)),
      );

  Map<String, dynamic> toJson() => {
        if (label != null) 'label': label,
        if (iconName != null) 'iconName': iconName,
        if (iconBase64 != null) 'iconBase64': iconBase64,
        if (backgroundColor != null) 'backgroundColor': backgroundColor,
        if (action != null) 'action': action!.toJson(),
      };
}

/// Regra visual independente da ação (ex.: pintar o botão quando OBS está gravando).
class ButtonFeedback {
  final String source;
  final String condition;
  final String? value;
  final String? activeColor;
  final String? activeLabel;
  final String? activeIconName;

  const ButtonFeedback({
    required this.source,
    this.condition = 'true',
    this.value,
    this.activeColor,
    this.activeLabel,
    this.activeIconName,
  });

  ButtonFeedback copyWith({
    String? source,
    String? condition,
    String? value,
    String? activeColor,
    String? activeLabel,
    String? activeIconName,
  }) =>
      ButtonFeedback(
        source: source ?? this.source,
        condition: condition ?? this.condition,
        value: value ?? this.value,
        activeColor: activeColor ?? this.activeColor,
        activeLabel: activeLabel ?? this.activeLabel,
        activeIconName: activeIconName ?? this.activeIconName,
      );

  factory ButtonFeedback.fromJson(Map<String, dynamic> json) => ButtonFeedback(
        source: json['source'] as String? ?? '',
        condition: json['condition'] as String? ?? 'true',
        value: json['value'] as String?,
        activeColor: json['activeColor'] as String?,
        activeLabel: json['activeLabel'] as String?,
        activeIconName: json['activeIconName'] as String?,
      );

  Map<String, dynamic> toJson() => {
        'source': source,
        'condition': condition,
        if (value != null && value!.isNotEmpty) 'value': value,
        if (activeColor != null && activeColor!.isNotEmpty) 'activeColor': activeColor,
        if (activeLabel != null && activeLabel!.isNotEmpty) 'activeLabel': activeLabel,
        if (activeIconName != null && activeIconName!.isNotEmpty) 'activeIconName': activeIconName,
      };
}
