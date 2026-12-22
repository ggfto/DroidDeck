import 'dart:collection';

import 'package:droiddeck/core/core.dart';

/// Onde cada botão fica na grade, com os botões grandes (que ocupam várias casas) e
/// deformação dinâmica em memória (ex.: formato em L quando outro botão ocupa um dos
/// quadrantes).
class GridPlacement {
  final DeckButton button;
  final int row;
  final int column;
  final int rowSpan;
  final int columnSpan;

  /// Células relativas `(dr, dc)` efetivamente ocupadas dentro de `rowSpan × columnSpan`.
  final Set<(int, int)> cells;

  GridPlacement(
    this.button,
    this.row,
    this.column,
    this.rowSpan,
    this.columnSpan, {
    Set<(int, int)>? cells,
  }) : cells = cells ??
            {
              for (var r = 0; r < rowSpan; r++)
                for (var c = 0; c < columnSpan; c++) (r, c),
            };

  /// Verdadeiro quando o botão não preenche o retângulo inteiro (ex.: formato em L).
  bool get isIrregular => cells.length < rowSpan * columnSpan;

  bool covers(int r, int c) => cells.contains((r - row, c - column));
}

class GridLayout {
  final int rows;
  final int columns;
  final List<GridPlacement> placements;

  /// Casas cobertas por algum botão ("linha,coluna").
  final Set<String> covered;

  GridLayout._(this.rows, this.columns, this.placements, this.covered);

  static String key(int row, int column) => '$row,$column';

  bool isFree(int row, int column) => !covered.contains(key(row, column));

  /// Retorna o [GridPlacement] que ocupa a casa `(row, column)`, ou null se estiver livre.
  GridPlacement? placementAt(int row, int column) {
    for (final p in placements) {
      if (p.covers(row, column)) return p;
    }
    return null;
  }

  /// Botões fora da grade somem; o tamanho é cortado na borda. Um botão grande não cobre
  /// casas ocupadas por outros botões: em memória, ele cede os quadrantes ocupados e
  /// mantém o maior bloco ortogonalmente conectado à sua âncora `(row, column)` (ex.: um
  /// 2×2 cujo quadrante `L1C2` recebe outro botão passa a ocupar os 3 quadrantes em L,
  /// preservando sua configuração 2×2 salva para voltar ao normal quando `L1C2` esvaziar).
  factory GridLayout.of(List<DeckButton> buttons, int rows, int columns) {
    final sorted = [...buttons]
      ..sort((a, b) => a.row != b.row ? a.row.compareTo(b.row) : a.column.compareTo(b.column));
    final covered = <String>{};
    final placements = <GridPlacement>[];
    // Âncoras de todos os botões: um vizinho grande nunca engole a casa principal de outro.
    final anchors = {
      for (final b in sorted)
        if (b.row >= 0 && b.column >= 0 && b.row < rows && b.column < columns)
          key(b.row, b.column),
    };

    const dirs = [(-1, 0), (1, 0), (0, -1), (0, 1)];

    for (final b in sorted) {
      if (b.row < 0 || b.column < 0 || b.row >= rows || b.column >= columns) continue;
      if (covered.contains(key(b.row, b.column))) continue;

      final maxColSpan = b.columnSpan.clamp(1, columns - b.column);
      final maxRowSpan = b.rowSpan.clamp(1, rows - b.row);

      if (maxColSpan == 1 && maxRowSpan == 1) {
        covered.add(key(b.row, b.column));
        placements.add(GridPlacement(b, b.row, b.column, 1, 1));
        continue;
      }

      // Coleta as células da caixa desejada que não conflitam com outros botões e faz
      // flood-fill ortogonal a partir da âncora para garantir uma única peça conectada.
      final available = <(int, int)>{};
      for (var r = b.row; r < b.row + maxRowSpan; r++) {
        for (var c = b.column; c < b.column + maxColSpan; c++) {
          final isAnchor = r == b.row && c == b.column;
          final k = key(r, c);
          if (!isAnchor && (covered.contains(k) || anchors.contains(k))) continue;
          available.add((r, c));
        }
      }

      final reachable = <(int, int)>{(b.row, b.column)};
      final queue = Queue<(int, int)>()..add((b.row, b.column));
      while (queue.isNotEmpty) {
        final (r, c) = queue.removeFirst();
        for (final (dr, dc) in dirs) {
          final nxt = (r + dr, c + dc);
          if (available.contains(nxt) && reachable.add(nxt)) {
            queue.add(nxt);
          }
        }
      }

      var maxR = b.row;
      var maxC = b.column;
      for (final (r, c) in reachable) {
        if (r > maxR) maxR = r;
        if (c > maxC) maxC = c;
        covered.add(key(r, c));
      }
      final effRowSpan = maxR - b.row + 1;
      final effColSpan = maxC - b.column + 1;
      final rel = {for (final (r, c) in reachable) (r - b.row, c - b.column)};
      placements.add(GridPlacement(
        b,
        b.row,
        b.column,
        effRowSpan,
        effColSpan,
        cells: rel,
      ));
    }
    return GridLayout._(rows, columns, placements, covered);
  }
}

/// Verifica se soltar [moved] em `(targetRow, targetCol)` fará algum botão maior ceder
/// esse quadrante em memória (sem alterar a configuração salva dele).
bool canDeformAt(
  GridLayout layout,
  DeckButton moved,
  int targetRow,
  int targetCol,
) {
  final target = layout.placementAt(targetRow, targetCol);
  if (target == null) return false;
  if (target.button.row == moved.row && target.button.column == moved.column) return false;
  // Soltar exatamente sobre a âncora faz troca de posição (swap), não deformação.
  if (target.row == targetRow && target.column == targetCol) return false;
  return target.cells.length > 1;
}

/// Aplica o movimento de [moved] para `(targetRow, targetCol)` sem modificar o tamanho
/// salvo de botões vizinhos.
///
/// - Se houver outro botão ancorado exatamente em `(targetRow, targetCol)`, troca de
///   lugar (swap).
/// - Caso contrário (casa vazia OU quadrante estendido de um botão maior), apenas move
///   [moved] para `(targetRow, targetCol)`: o botão maior cede o quadrante em memória
///   no [GridLayout] e recupera seu tamanho original assim que a casa voltar a ficar livre.
List<DeckButton> applyDropOnGrid(
  List<DeckButton> buttons,
  DeckButton moved,
  int targetRow,
  int targetCol,
) {
  final srcIdx = buttons.indexWhere(
    (b) => (moved.id.isNotEmpty && b.id == moved.id) || (b.row == moved.row && b.column == moved.column),
  );
  if (srcIdx == -1) return List<DeckButton>.from(buttons);
  final src = buttons[srcIdx];
  if (src.row == targetRow && src.column == targetCol) {
    return List<DeckButton>.from(buttons);
  }

  final out = List<DeckButton>.from(buttons);
  final anchorIdx = out.indexWhere(
    (b) => b.row == targetRow && b.column == targetCol,
  );

  if (anchorIdx != -1 && anchorIdx != srcIdx) {
    out[anchorIdx] = out[anchorIdx].copyWith(row: src.row, column: src.column);
  }
  out[srcIdx] = src.copyWith(row: targetRow, column: targetCol);
  return out;
}

/// Reorganiza os botões numa grade de [columns] colunas, em ordem de leitura (linha,
/// depois coluna, como estavam). Para o deck num aparelho menor que o celular que
/// define a grade (iPhone em pé, por exemplo): os botões continuam todos lá, na mesma
/// ordem, sem teclas minúsculas. Botões grandes mantêm o tamanho, cortado na largura.
/// Devolve cópias com a posição nova; o id continua o mesmo.
List<DeckButton> reflowButtons(List<DeckButton> buttons, int columns) {
  final sorted = [...buttons]
    ..sort((a, b) => a.row != b.row ? a.row.compareTo(b.row) : a.column.compareTo(b.column));
  final taken = <String>{};
  final out = <DeckButton>[];
  bool fits(int r, int c, int rs, int cs) {
    if (c + cs > columns) return false;
    for (var y = r; y < r + rs; y++) {
      for (var x = c; x < c + cs; x++) {
        if (taken.contains(GridLayout.key(y, x))) return false;
      }
    }
    return true;
  }

  var cursor = 0; // próxima casa livre em ordem de leitura
  for (final b in sorted) {
    final cs = b.columnSpan.clamp(1, columns);
    final rs = b.rowSpan < 1 ? 1 : b.rowSpan;
    var i = cursor;
    while (!fits(i ~/ columns, i % columns, rs, cs)) {
      i++;
    }
    final r = i ~/ columns, c = i % columns;
    for (var y = r; y < r + rs; y++) {
      for (var x = c; x < c + cs; x++) {
        taken.add(GridLayout.key(y, x));
      }
    }
    while (taken.contains(GridLayout.key(cursor ~/ columns, cursor % columns))) {
      cursor++;
    }
    out.add(b.copyWith(row: r, column: c, columnSpan: cs, rowSpan: rs));
  }
  return out;
}
