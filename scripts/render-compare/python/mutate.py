"""Deliberately broken copies of a PDF for the self-test of scripts/render-compare.ps1.

    python mutate.py <input.pdf> <output dir>

Each mutation imitates one kind of writer bug on the first page and is written as <output dir>/<stem>~<mutation>.pdf.
The comparison must report every one of them as a failure in every renderer; otherwise the tolerance is too loose.

  glyph-removed    the last glyph of a text run on a body line is dropped (a missing letter)
  glyph-changed    the last glyph of that run is replaced by another glyph of the same font (a wrong letter)
  text-shifted     one line of body text is moved 1 pt to the right (a wrong glyph position)
  line-removed     one thin filled rectangle (a table rule) is dropped
  colour-changed   the first non-grey fill colour has its red and blue swapped (a wrong colour, e.g. BGR order)
  alpha-dropped    the constant fill alpha of the first transparent graphics state is set to 1 (a lost transparency)
  largest-text-removed  the text run of the largest font size (title or watermark) is dropped (missing text)
  image-removed    the largest image is not painted (a missing image)
  image-mirrored   the largest image is mirrored left to right (a wrong image orientation)

A mutation the page offers nothing for (no rule, no colour, no transparency) is skipped and reported as such.
"""

import pathlib
import sys

import pikepdf


def operations(page):
    return list(pikepdf.parse_content_stream(page))


def save(pdf, page, ops, path):
    page.Contents = pdf.make_stream(pikepdf.unparse_content_stream(ops))
    pdf.save(path, deterministic_id=True)


def glyph_count(array):
    return sum(len(bytes(item)) // 2 for item in array if isinstance(item, pikepdf.String))


def body_run(ops):
    """A TJ with at least four glyphs in the middle of the page (not the title, not the footer): a defect among other text."""
    runs = [index for index, (operands, operator) in enumerate(ops) if str(operator) == "TJ" and glyph_count(operands[0]) >= 4]
    return runs[len(runs) // 2] if runs else None


def last_glyph(array):
    """Index of the last string of the array and the two bytes (glyph ID, Identity-H) of its last glyph."""
    position = max(i for i, item in enumerate(array) if isinstance(item, pikepdf.String) and len(bytes(item)) >= 2)
    return position, bytes(array[position])[-2:]


def replace_last_glyph(ops, index, replacement):
    operands, operator = ops[index]
    items = list(operands[0])
    position, _ = last_glyph(items)
    data = bytes(items[position])[:-2] + replacement
    if data:
        items[position] = pikepdf.String(data)
    else:
        # the string held only this glyph: drop it and the adjustment before it, nothing follows it in the run
        del items[position]
        if position > 0 and not isinstance(items[position - 1], pikepdf.String):
            del items[position - 1]
    ops[index] = pikepdf.ContentStreamInstruction([pikepdf.Array(items)], operator)


def glyph_removed(ops):
    index = body_run(ops)
    if index is None:
        return None
    _, glyph = last_glyph(list(ops[index][0][0]))
    replace_last_glyph(ops, index, b"")
    return f"operator #{index}: last glyph {glyph.hex()} of the run removed"


def glyph_changed(ops):
    index = body_run(ops)
    if index is None:
        return None
    array = list(ops[index][0][0])
    _, glyph = last_glyph(array)
    first = next(bytes(item)[:2] for item in array if isinstance(item, pikepdf.String) and len(bytes(item)) >= 2)
    if first == glyph:
        return None
    replace_last_glyph(ops, index, first)
    return f"operator #{index}: last glyph {glyph.hex()} of the run replaced by the first one, {first.hex()}"

def text_shifted(ops):
    index = body_run(ops)
    if index is None:
        return None
    # the Tm that positions this run
    for tm in range(index, -1, -1):
        operands, operator = ops[tm]
        if str(operator) == "Tm":
            values = [float(v) for v in operands]
            values[4] += 1.0
            ops[tm] = pikepdf.ContentStreamInstruction(values, operator)
            return f"operator #{tm}: text matrix x + 1 pt"
    return None


def line_removed(ops):
    for index, (operands, operator) in enumerate(ops):
        if str(operator) == "re" and index + 1 < len(ops) and str(ops[index + 1][1]) == "f":
            width, height = float(operands[2]), float(operands[3])
            if min(width, height) <= 1.5 and max(width, height) >= 50:
                del ops[index:index + 2]
                return f"operator #{index}: rule {width:.1f} x {height:.1f} pt removed"
    return None


def colour_changed(ops):
    for index, (operands, operator) in enumerate(ops):
        if str(operator) == "rg":
            r, g, b = (float(v) for v in operands)
            if abs(r - b) > 0.3:
                ops[index] = pikepdf.ContentStreamInstruction([b, g, r], operator)
                return f"operator #{index}: fill colour {r:.3f} {g:.3f} {b:.3f} -> {b:.3f} {g:.3f} {r:.3f}"
    return None


def largest_text_removed(ops):
    size, best, best_size = 0.0, None, 0.0
    for index, (operands, operator) in enumerate(ops):
        name = str(operator)
        if name == "Tf":
            size = float(operands[1])
        elif name == "TJ" and size > best_size and glyph_count(operands[0]) >= 3:
            best, best_size = index, size
    if best is None:
        return None
    del ops[best]
    return f"operator #{best}: the text run of the largest font size ({best_size:g} pt) removed"


def image_ops(ops):
    """Indices of (cm, Do) pairs that paint an image: q <matrix> cm /Name Do Q."""
    return [(index - 1, index) for index, (operands, operator) in enumerate(ops)
            if str(operator) == "Do" and index > 0 and str(ops[index - 1][1]) == "cm"]


def largest_image(ops):
    pairs = image_ops(ops)
    if not pairs:
        return None
    # the largest area |a d - b c| of the image matrix
    return max(pairs, key=lambda p: abs(float(ops[p[0]][0][0]) * float(ops[p[0]][0][3]) - float(ops[p[0]][0][1]) * float(ops[p[0]][0][2])))


def image_removed(ops):
    pair = largest_image(ops)
    if pair is None:
        return None
    name = ops[pair[1]][0][0]
    del ops[pair[1]]
    return f"operator #{pair[1]}: the largest image ({name}) not painted"


def image_mirrored(ops):
    pair = largest_image(ops)
    if pair is None:
        return None
    a, b, c, d, e, f = (float(v) for v in ops[pair[0]][0])
    # mirror the unit square horizontally: x -> 1 - x, so the image keeps its place but is flipped left to right
    ops[pair[0]] = pikepdf.ContentStreamInstruction([-a, -b, c, d, e + a, f + b], ops[pair[0]][1])
    return f"operator #{pair[0]}: the largest image ({ops[pair[1]][0][0]}) mirrored left to right"


MUTATIONS = {
    "glyph-removed": glyph_removed,
    "glyph-changed": glyph_changed,
    "text-shifted": text_shifted,
    "line-removed": line_removed,
    "colour-changed": colour_changed,
    "largest-text-removed": largest_text_removed,
    "image-removed": image_removed,
    "image-mirrored": image_mirrored,
}


def alpha_dropped(pdf, page):
    states = page.Resources.get("/ExtGState", {})
    for name, state in states.items():
        if "/ca" in state and float(state.ca) < 1:
            state.ca = 1
            if "/CA" in state:
                state.CA = 1
            return f"graphics state {name}: fill alpha set to 1"
    return None


def main():
    source, output = pathlib.Path(sys.argv[1]), pathlib.Path(sys.argv[2])
    output.mkdir(parents=True, exist_ok=True)
    for name in list(MUTATIONS) + ["alpha-dropped"]:
        with pikepdf.open(source) as pdf:
            page = pdf.pages[0]
            target = output / f"{source.stem}~{name}.pdf"
            if name == "alpha-dropped":
                detail = alpha_dropped(pdf, page)
                if detail:
                    pdf.save(target, deterministic_id=True)
            else:
                ops = operations(page)
                detail = MUTATIONS[name](ops)
                if detail:
                    save(pdf, page, ops, target)
            print(f"{name}\t{detail or 'skipped: nothing to mutate on page 1'}", flush=True)


if __name__ == "__main__":
    main()
