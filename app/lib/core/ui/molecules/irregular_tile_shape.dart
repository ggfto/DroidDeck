import 'dart:math' as math;

import 'package:flutter/material.dart';
import 'package:flutter/rendering.dart';

/// Geometria de um botão irregular (deformado, ex.: formato em L) dentro da sua caixa
/// delimitadora `columnSpan × rowSpan`.
///
/// Fornece o contorno vetorial unificado (células + pontes entre células adjacentes,
/// com cantos externos e internos arredondados) e o maior retângulo inscrito onde o
/// conteúdo (ícone, rótulo, gráfico) cabe sem ser cortado pelo quadrante vazio.
class DeckTileShape {
  final Set<(int, int)> cells;
  final int rowSpan;
  final int columnSpan;
  final double cellSize;
  final double spacing;

  const DeckTileShape({
    required this.cells,
    required this.rowSpan,
    required this.columnSpan,
    required this.cellSize,
    required this.spacing,
  });

  /// Maior retângulo inscrito nas células ocupadas, em coordenadas locais do widget.
  Rect get contentRect => computeLargestInscribedRect(
        cells: cells,
        rowSpan: rowSpan,
        columnSpan: columnSpan,
        cellSize: cellSize,
        spacing: spacing,
      );

  /// Constrói o contorno fechado do polígono ortogonal das células ocupadas.
  Path buildPath({double radius = 10.0, double inset = 0.0}) =>
      buildOrthogonalCellsPath(
        cells: cells,
        rowSpan: rowSpan,
        columnSpan: columnSpan,
        cellSize: cellSize,
        spacing: spacing,
        radius: radius,
        inset: inset,
      );

  @override
  bool operator ==(Object other) {
    if (identical(this, other)) return true;
    if (other is! DeckTileShape) return false;
    if (rowSpan != other.rowSpan ||
        columnSpan != other.columnSpan ||
        cellSize != other.cellSize ||
        spacing != other.spacing ||
        cells.length != other.cells.length) {
      return false;
    }
    return cells.containsAll(other.cells);
  }

  @override
  int get hashCode => Object.hash(rowSpan, columnSpan, cellSize, spacing, cells.length);
}

/// Entrega a forma irregular ao [DeckTile] descendente, quando o botão foi deformado.
class DeckTileShapeScope extends InheritedWidget {
  final DeckTileShape shape;

  const DeckTileShapeScope({
    super.key,
    required this.shape,
    required super.child,
  });

  static DeckTileShape? maybeOf(BuildContext context) =>
      context.dependOnInheritedWidgetOfExactType<DeckTileShapeScope>()?.shape;

  @override
  bool updateShouldNotify(DeckTileShapeScope oldWidget) => shape != oldWidget.shape;
}

/// Restringe o hit-testing ao [path] fornecido: toques fora do contorno atravessam para
/// os botões vizinhos (ex.: o botão colocado no quadrante cedido de um L).
class PathHitTest extends SingleChildRenderObjectWidget {
  final Path path;

  const PathHitTest({
    super.key,
    required this.path,
    required super.child,
  });

  @override
  RenderObject createRenderObject(BuildContext context) => _RenderPathHitTest(path);

  @override
  void updateRenderObject(BuildContext context, RenderObject renderObject) {
    (renderObject as _RenderPathHitTest).path = path;
  }
}

class _RenderPathHitTest extends RenderProxyBox {
  Path _path;

  _RenderPathHitTest(this._path);

  set path(Path value) {
    _path = value;
  }

  @override
  bool hitTest(BoxHitTestResult result, {required Offset position}) {
    if (!_path.contains(position)) return false;
    return super.hitTest(result, position: position);
  }
}

/// Recorta um botão irregular no seu contorno, bloqueia cliques fora da forma e
/// opcionalmente desenha uma borda de destaque (seleção ou alvo de arrasto) seguindo
/// exatamente o polígono.
class IrregularTileClip extends StatelessWidget {
  final DeckTileShape shape;
  final double radius;
  final Color? borderColor;
  final double borderWidth;
  final Widget child;

  const IrregularTileClip({
    super.key,
    required this.shape,
    this.radius = 10.0,
    this.borderColor,
    this.borderWidth = 3.0,
    required this.child,
  });

  @override
  Widget build(BuildContext context) {
    final path = shape.buildPath(radius: radius);
    Widget out = ClipPath(
      clipper: _FixedPathClipper(path),
      child: child,
    );
    if (borderColor != null && borderColor!.a > 0) {
      out = CustomPaint(
        foregroundPainter: _PathBorderPainter(
          path: shape.buildPath(radius: radius, inset: borderWidth / 2),
          color: borderColor!,
          strokeWidth: borderWidth,
        ),
        child: out,
      );
    }
    return PathHitTest(path: path, child: out);
  }
}

class _FixedPathClipper extends CustomClipper<Path> {
  final Path path;
  const _FixedPathClipper(this.path);

  @override
  Path getClip(Size size) => path;

  @override
  bool shouldReclip(covariant _FixedPathClipper oldClipper) => true;
}

class _PathBorderPainter extends CustomPainter {
  final Path path;
  final Color color;
  final double strokeWidth;

  const _PathBorderPainter({
    required this.path,
    required this.color,
    required this.strokeWidth,
  });

  @override
  void paint(Canvas canvas, Size size) {
    final paint = Paint()
      ..color = color
      ..style = PaintingStyle.stroke
      ..strokeWidth = strokeWidth
      ..strokeJoin = StrokeJoin.round;
    canvas.drawPath(path, paint);
  }

  @override
  bool shouldRepaint(covariant _PathBorderPainter oldDelegate) =>
      oldDelegate.color != color || oldDelegate.strokeWidth != strokeWidth;
}

/// Calcula o maior retângulo completamente coberto por [cells], em pixels locais.
/// Em caso de empate de área (como num L de 2×2), prefere a orientação mais larga para
/// favorecer a leitura do rótulo.
Rect computeLargestInscribedRect({
  required Set<(int, int)> cells,
  required int rowSpan,
  required int columnSpan,
  required double cellSize,
  required double spacing,
}) {
  final step = cellSize + spacing;
  if (cells.isEmpty) {
    return Rect.fromLTWH(0, 0, cellSize, cellSize);
  }

  double bestArea = -1;
  double bestWidth = -1;
  Rect best = Rect.fromLTWH(0, 0, cellSize, cellSize);

  for (var r0 = 0; r0 < rowSpan; r0++) {
    for (var c0 = 0; c0 < columnSpan; c0++) {
      if (!cells.contains((r0, c0))) continue;
      for (var r1 = r0; r1 < rowSpan; r1++) {
        for (var c1 = c0; c1 < columnSpan; c1++) {
          var full = true;
          for (var r = r0; r <= r1 && full; r++) {
            for (var c = c0; c <= c1; c++) {
              if (!cells.contains((r, c))) {
                full = false;
                break;
              }
            }
          }
          if (!full) continue;
          final w = (c1 - c0 + 1) * cellSize + (c1 - c0) * spacing;
          final h = (r1 - r0 + 1) * cellSize + (r1 - r0) * spacing;
          final area = w * h;
          if (area > bestArea + 0.5 || ((area - bestArea).abs() <= 0.5 && w > bestWidth)) {
            bestArea = area;
            bestWidth = w;
            best = Rect.fromLTWH(c0 * step, r0 * step, w, h);
          }
        }
      }
    }
  }
  return best;
}

/// Constrói um [Path] ortogonal unificado para [cells], preenchendo automaticamente as
/// pontes (`spacing`) entre células adjacentes e arredondando todos os cantos (externos
/// convexos e internos côncavos) sem depender de operações booleanas de path.
Path buildOrthogonalCellsPath({
  required Set<(int, int)> cells,
  required int rowSpan,
  required int columnSpan,
  required double cellSize,
  required double spacing,
  double radius = 10.0,
  double inset = 0.0,
}) {
  if (cells.isEmpty || rowSpan <= 0 || columnSpan <= 0) return Path();

  final gxCount = columnSpan * 2 - 1;
  final gyCount = rowSpan * 2 - 1;

  // Coordenadas X e Y das fronteiras da micro-grade (faixas pares = célula, ímpares = vão).
  final xs = List<double>.filled(gxCount + 1, 0);
  final ys = List<double>.filled(gyCount + 1, 0);
  var cur = 0.0;
  for (var i = 0; i < gxCount; i++) {
    xs[i] = cur;
    cur += i.isEven ? cellSize : spacing;
  }
  xs[gxCount] = cur;

  cur = 0.0;
  for (var i = 0; i < gyCount; i++) {
    ys[i] = cur;
    cur += i.isEven ? cellSize : spacing;
  }
  ys[gyCount] = cur;

  bool filled(int gy, int gx) {
    if (gy < 0 || gx < 0 || gy >= gyCount || gx >= gxCount) return false;
    final r = gy ~/ 2;
    final c = gx ~/ 2;
    if (gy.isEven && gx.isEven) return cells.contains((r, c));
    if (gy.isEven && gx.isOdd) {
      return cells.contains((r, c)) && cells.contains((r, c + 1));
    }
    if (gy.isOdd && gx.isEven) {
      return cells.contains((r, c)) && cells.contains((r + 1, c));
    }
    return cells.contains((r, c)) &&
        cells.contains((r, c + 1)) &&
        cells.contains((r + 1, c)) &&
        cells.contains((r + 1, c + 1));
  }

  // Coleta as arestas de fronteira em sentido horário (interior à direita).
  // Como interseções ímpares só acendem com os 4 vizinhos cheios, nenhum vértice tem
  // grau 4: cada vértice de fronteira tem exatamente uma saída.
  final nextVertex = <(int, int), (int, int)>{};
  for (var gy = 0; gy < gyCount; gy++) {
    for (var gx = 0; gx < gxCount; gx++) {
      if (!filled(gy, gx)) continue;
      if (!filled(gy - 1, gx)) nextVertex[(gx, gy)] = (gx + 1, gy);
      if (!filled(gy, gx + 1)) nextVertex[(gx + 1, gy)] = (gx + 1, gy + 1);
      if (!filled(gy + 1, gx)) nextVertex[(gx + 1, gy + 1)] = (gx, gy + 1);
      if (!filled(gy, gx - 1)) nextVertex[(gx, gy + 1)] = (gx, gy);
    }
  }

  final path = Path()..fillType = PathFillType.evenOdd;
  final visited = <(int, int)>{};

  for (final start in nextVertex.keys) {
    if (visited.contains(start)) continue;
    final raw = <(int, int)>[];
    var v = start;
    while (!visited.contains(v)) {
      visited.add(v);
      raw.add(v);
      final nxt = nextVertex[v];
      if (nxt == null) break;
      v = nxt;
    }
    if (raw.length < 4) continue;

    // Remove pontos colineares para ficar só com os cantos reais do polígono.
    final corners = <Offset>[];
    for (var i = 0; i < raw.length; i++) {
      final prev = raw[(i - 1 + raw.length) % raw.length];
      final curr = raw[i];
      final next = raw[(i + 1) % raw.length];
      final dx1 = (curr.$1 - prev.$1).sign;
      final dy1 = (curr.$2 - prev.$2).sign;
      final dx2 = (next.$1 - curr.$1).sign;
      final dy2 = (next.$2 - curr.$2).sign;
      if (dx1 == dx2 && dy1 == dy2) continue;

      // Aplica o recuo (inset) para dentro do polígono ao longo das duas normais.
      var px = xs[curr.$1];
      var py = ys[curr.$2];
      if (inset != 0) {
        // Normal interior de uma aresta (dx, dy) em sentido horário é (-dy, dx).
        final nx1 = -dy1.toDouble();
        final ny1 = dx1.toDouble();
        final nx2 = -dy2.toDouble();
        final ny2 = dx2.toDouble();
        px += (nx1 + nx2) * inset;
        py += (ny1 + ny2) * inset;
      }
      corners.add(Offset(px, py));
    }

    if (corners.length < 3) continue;

    // Traça o loop arredondando cada canto (convexo e côncavo).
    for (var i = 0; i < corners.length; i++) {
      final prev = corners[(i - 1 + corners.length) % corners.length];
      final curr = corners[i];
      final next = corners[(i + 1) % corners.length];

      final v1 = prev - curr;
      final v2 = next - curr;
      final len1 = v1.distance;
      final len2 = v2.distance;
      final r = math.min(radius, math.min(len1, len2) * 0.45);
      final pBefore = len1 > 0 ? curr + (v1 / len1) * r : curr;
      final pAfter = len2 > 0 ? curr + (v2 / len2) * r : curr;

      if (i == 0) {
        path.moveTo(pBefore.dx, pBefore.dy);
      } else {
        path.lineTo(pBefore.dx, pBefore.dy);
      }
      path.quadraticBezierTo(curr.dx, curr.dy, pAfter.dx, pAfter.dy);
    }
    path.close();
  }

  return path;
}
