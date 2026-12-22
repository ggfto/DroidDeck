import 'package:droiddeck/core/core.dart';
import 'package:droiddeck/src/stream_deck/layout/grid_placement.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';

DeckButton _btn(
  String id,
  int row,
  int col, {
  int rowSpan = 1,
  int columnSpan = 1,
}) =>
    DeckButton(
      id: id,
      row: row,
      column: col,
      label: id,
      rowSpan: rowSpan,
      columnSpan: columnSpan,
    );

void main() {
  group('Deformable multi-cell buttons (in-memory layout)', () {
    test('arrastar 1x1 para L1C2 de um 2x2 deforma o 2x2 em memória sem alterar a config salva', () {
      final big = _btn('big', 0, 0, rowSpan: 2, columnSpan: 2);
      final small = _btn('small', 0, 2);

      final before = GridLayout.of([big, small], 3, 4);
      expect(canDeformAt(before, small, 0, 1), isTrue);

      final result = applyDropOnGrid([big, small], small, 0, 1);
      final savedBig = result.firstWhere((b) => b.id == 'big');
      final savedSmall = result.firstWhere((b) => b.id == 'small');

      // Configuração salva de `big` permanece 2×2 intacta!
      expect(savedBig.row, 0);
      expect(savedBig.column, 0);
      expect(savedBig.rowSpan, 2);
      expect(savedBig.columnSpan, 2);
      expect(savedSmall.row, 0);
      expect(savedSmall.column, 1);

      // Em memória, GridLayout deforma `big` em L de 3 quadrantes.
      final layout = GridLayout.of(result, 3, 4);
      expect(layout.placements.length, 2);
      final bigPlace = layout.placementAt(0, 0)!;
      expect(bigPlace.button.id, 'big');
      expect(bigPlace.isIrregular, isTrue);
      expect(bigPlace.cells, {(0, 0), (1, 0), (1, 1)});
      expect(layout.placementAt(0, 1)?.button.id, 'small');
      expect(layout.isFree(0, 2), isTrue);

      // Ao mover `small` para longe, `big` volta automaticamente para 2×2!
      final restored = applyDropOnGrid(result, savedSmall, 0, 2);
      final restoredLayout = GridLayout.of(restored, 3, 4);
      final restoredBig = restoredLayout.placementAt(0, 0)!;
      expect(restoredBig.isIrregular, isFalse);
      expect(restoredBig.cells, {(0, 0), (0, 1), (1, 0), (1, 1)});
    });

    test('ceder dois quadrantes opostos de um 2x2 nunca cria ilhas desconectadas', () {
      final big = _btn('big', 0, 0, rowSpan: 2, columnSpan: 2);
      final a = _btn('a', 0, 1);
      final b = _btn('b', 1, 0);

      final layout = GridLayout.of([big, a, b], 3, 4);
      final bigPlace = layout.placementAt(0, 0)!;
      // (1,1) ficaria isolado na diagonal -> fica livre em vez de virar ilha desconectada.
      expect(bigPlace.cells, {(0, 0)});
      expect(bigPlace.isIrregular, isFalse);
      expect(layout.isFree(1, 1), isTrue);
    });

    test('soltar exatamente sobre a âncora (0,0) de um 2x2 faz swap clássico', () {
      final big = _btn('big', 0, 0, rowSpan: 2, columnSpan: 2);
      final small = _btn('small', 0, 2);

      final before = GridLayout.of([big, small], 3, 4);
      expect(canDeformAt(before, small, 0, 0), isFalse);

      final result = applyDropOnGrid([big, small], small, 0, 0);
      final newBig = result.firstWhere((b) => b.id == 'big');
      final newSmall = result.firstWhere((b) => b.id == 'small');

      expect(newSmall.row, 0);
      expect(newSmall.column, 0);
      expect(newBig.row, 0);
      expect(newBig.column, 2);
      expect(newBig.rowSpan, 2);
      expect(newBig.columnSpan, 2);
    });

    test('botão 3x1 bloqueado no meio (0,1) para na âncora (0,0) e volta a 3x1 quando desocupa', () {
      final bar = _btn('bar', 0, 0, rowSpan: 1, columnSpan: 3);
      final blocker = _btn('b', 0, 1);

      final layout = GridLayout.of([bar, blocker], 3, 4);
      expect(layout.placementAt(0, 0)?.cells, {(0, 0)});
      expect(layout.placementAt(0, 1)?.button.id, 'b');
      expect(layout.isFree(0, 2), isTrue);

      final cleared = GridLayout.of([bar], 3, 4);
      expect(cleared.placementAt(0, 0)?.cells, {(0, 0), (0, 1), (0, 2)});
    });

    test('geometria do polígono em L exclui o quadrante cedido e inscreve conteúdo dentro da forma', () {
      const cell = 100.0;
      const spacing = 10.0;
      const shape = DeckTileShape(
        cells: {(0, 0), (1, 0), (1, 1)},
        rowSpan: 2,
        columnSpan: 2,
        cellSize: cell,
        spacing: spacing,
      );

      final path = shape.buildPath(radius: 8);
      expect(path.contains(const Offset(50, 50)), isTrue);
      expect(path.contains(const Offset(50, 160)), isTrue);
      expect(path.contains(const Offset(160, 160)), isTrue);
      expect(path.contains(const Offset(50, 105)), isTrue);
      expect(path.contains(const Offset(105, 160)), isTrue);
      expect(path.contains(const Offset(160, 50)), isFalse);

      final rect = shape.contentRect;
      expect(rect, const Rect.fromLTWH(0, 110, 210, 100));
    });

    testWidgets('hit-test no quadrante cedido L1C2 acerta o botão 1x1 e não o botão em L',
        (tester) async {
      var lTaps = 0;
      var smallTaps = 0;

      const cell = 100.0;
      const spacing = 10.0;
      const step = cell + spacing;
      const shape = DeckTileShape(
        cells: {(0, 0), (1, 0), (1, 1)},
        rowSpan: 2,
        columnSpan: 2,
        cellSize: cell,
        spacing: spacing,
      );

      await tester.pumpWidget(
        MaterialApp(
          home: Scaffold(
            body: Center(
              child: SizedBox(
                width: 210,
                height: 210,
                child: Stack(
                  children: [
                    Positioned(
                      left: step,
                      top: 0,
                      width: cell,
                      height: cell,
                      child: DeckTile(
                        onTap: () => smallTaps++,
                        child: const Text('SMALL'),
                      ),
                    ),
                    Positioned(
                      left: 0,
                      top: 0,
                      width: 210,
                      height: 210,
                      child: DeckTileShapeScope(
                        shape: shape,
                        child: IrregularTileClip(
                          shape: shape,
                          child: DeckTile(
                            onTap: () => lTaps++,
                            child: const Text('LSHAPE'),
                          ),
                        ),
                      ),
                    ),
                  ],
                ),
              ),
            ),
          ),
        ),
      );

      final origin = tester.getTopLeft(find.byType(Stack).first);
      await tester.tapAt(origin + const Offset(160, 50));
      await tester.pump();
      expect(smallTaps, 1);
      expect(lTaps, 0);

      await tester.tapAt(origin + const Offset(160, 160));
      await tester.pump();
      expect(smallTaps, 1);
      expect(lTaps, 1);
    });
  });
}
