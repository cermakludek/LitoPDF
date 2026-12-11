"""Renders PDF pages with poppler (pdftoppm) or PDFium (pypdfium2) for scripts/render-compare.ps1.

    python render.py <poppler|pdfium> <pdf dir> <reference dir> <output dir> <dpi>

For every <name>.pdf the number of pages to render is the number of reference pages in <reference dir>/<name>/pages.json
(heavy documents: the first pages only). Writes <output dir>/<name>/page-NNN.png and <output dir>/<name>/info.json with
the page count of the whole document as the renderer sees it, the size of every rendered page in points and pixels, the
renderer version and an error message when the document could not be opened or rendered.
"""

import json
import pathlib
import re
import subprocess
import sys
import traceback


def poppler_version():
    run = subprocess.run(["pdftoppm", "-v"], capture_output=True, text=True)
    match = re.search(r"pdftoppm version ([\w.\-+]+)", run.stdout + run.stderr)
    return "poppler " + (match.group(1) if match else "unknown")


def render_poppler(pdf, out, pages, dpi):
    info = subprocess.run(["pdfinfo", "-f", "1", "-l", str(max(pages, 1)), str(pdf)], capture_output=True, text=True)
    if info.returncode != 0:
        raise RuntimeError(f"pdfinfo exit {info.returncode}: {info.stderr.strip()}")
    count = int(re.search(r"^Pages:\s+(\d+)", info.stdout, re.M).group(1))
    sizes = {int(m.group(1)): (float(m.group(2)), float(m.group(3)))
             for m in re.finditer(r"^Page\s+(\d+) size:\s+([\d.]+) x ([\d.]+) pts", info.stdout, re.M)}
    if not sizes and count >= 1:
        # pdfinfo prints only "Page size:" when the range is a single page
        match = re.search(r"^Page size:\s+([\d.]+) x ([\d.]+) pts", info.stdout, re.M)
        sizes = {1: (float(match.group(1)), float(match.group(2)))}
    result = []
    for number in range(1, min(pages, count) + 1):
        stem = out / f"page-{number:03d}"
        run = subprocess.run(["pdftoppm", "-png", "-r", str(dpi), "-f", str(number), "-l", str(number), "-singlefile", str(pdf), str(stem)],
                             capture_output=True, text=True)
        if run.returncode != 0:
            raise RuntimeError(f"pdftoppm page {number} exit {run.returncode}: {run.stderr.strip()}")
        warnings = run.stderr.strip()
        width, height = sizes[number]
        result.append({"widthPt": width, "heightPt": height, "warnings": warnings})
    return count, result


def pdfium_version():
    import pypdfium2
    return f"PDFium {pypdfium2.PDFIUM_INFO} (pypdfium2 {pypdfium2.PYPDFIUM_INFO})"


def render_exact(page, scale):
    """The page at exactly `scale` pixels per point, like poppler and pdf.js.

    PdfPage.render sizes the bitmap to ceil(page size x scale) and stretches the page onto it (FPDF_RenderPageBitmap), so
    two pages a fraction of a point apart in size are drawn at slightly different scales: the Skia-writer reference
    rounds its MediaBox to whole points (842 x 595 for A4 landscape, 841.89 x 595.28), and the same content then drifts
    by up to a pixel across the page. FPDF_RenderPageBitmapWithMatrix draws at the given scale into the same bitmap
    size, with the render options PdfPage.render would use (annotations drawn).
    """
    import math
    import pypdfium2 as pdfium
    import pypdfium2.raw as pdfium_c
    from pypdfium2._helpers.page import _parse_renderopts

    width = math.ceil(page.get_width() * scale)
    height = math.ceil(page.get_height() * scale)
    cl_format, rev_byteorder, fill_color, flags = _parse_renderopts(page, draw_annots=True)
    bitmap = pdfium.PdfBitmap.new_native(width, height, format=cl_format, rev_byteorder=rev_byteorder)
    bitmap.fill_rect(fill_color, 0, 0, width, height)
    matrix = pdfium_c.FS_MATRIX(scale, 0, 0, scale, 0, 0)
    clip = pdfium_c.FS_RECTF(0, 0, width, height)
    pdfium_c.FPDF_RenderPageBitmapWithMatrix(bitmap, page, matrix, clip, flags)
    return bitmap


def render_pdfium(pdf, out, pages, dpi):
    import pypdfium2 as pdfium
    document = pdfium.PdfDocument(str(pdf))
    try:
        count = len(document)
        result = []
        for index in range(min(pages, count)):
            page = document[index]
            width, height = page.get_size()
            bitmap = render_exact(page, dpi / 72)
            bitmap.to_pil().convert("RGB").save(out / f"page-{index + 1:03d}.png")
            result.append({"widthPt": width, "heightPt": height, "warnings": ""})
            page.close()
        return count, result
    finally:
        document.close()


RENDERERS = {"poppler": (poppler_version, render_poppler), "pdfium": (pdfium_version, render_pdfium)}


def main():
    renderer, pdf_dir, reference_dir, output_dir, dpi = sys.argv[1:6]
    version, render = RENDERERS[renderer]
    pdf_dir, reference_dir, output_dir, dpi = pathlib.Path(pdf_dir), pathlib.Path(reference_dir), pathlib.Path(output_dir), int(dpi)
    output_dir.mkdir(parents=True, exist_ok=True)
    print(version(), flush=True)
    (output_dir / "version.txt").write_text(version())
    for pdf in sorted(pdf_dir.glob("*.pdf")):
        name = pdf.stem
        # a self-test mutation <document>~<mutation> is compared with the reference of <document>
        manifest = reference_dir / name.split("~")[0] / "pages.json"
        pages = len(json.loads(manifest.read_text(encoding="utf-8"))["pages"]) if manifest.exists() else 1
        out = output_dir / name
        out.mkdir(parents=True, exist_ok=True)
        info = {"document": name, "renderer": renderer, "dpi": dpi, "pageCount": None, "pages": [], "error": None}
        try:
            info["pageCount"], rendered = render(pdf, out, pages, dpi)
            info["pages"] = rendered
        except Exception as exception:  # a renderer failure is a result, not a crash of the run
            info["error"] = f"{type(exception).__name__}: {exception}"
            traceback.print_exc()
        (out / "info.json").write_text(json.dumps(info, indent=2), encoding="utf-8")
        print(f"{renderer} {name}: {len(info['pages'])} page(s) of {info['pageCount']}" + (f", ERROR {info['error']}" if info["error"] else ""), flush=True)


if __name__ == "__main__":
    main()
