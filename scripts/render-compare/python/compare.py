"""Page comparison of scripts/render-compare.ps1.

    python compare.py <reference raster dir> <renders dir> <parity renders dir> <output dir> <dpi> <renderer> ...

<reference raster dir>/<doc>/page-NNN.png and pages.json come from `LitoPDF.GoldenDocuments images` (Skia, GenerateImages).
<renders dir>/<renderer>/<doc>/ holds the pages of the PDF under test (LitoPDF's own writer) as each renderer drew them,
<parity renders dir>/<renderer>/<doc>/ the pages of the same document written by Skia's SKDocument PDF writer, drawn by the
same renderer. A document named <doc>~<mutation> (self-test) is compared with the references of <doc>.

Two comparisons per page and renderer, both with the same algorithm and their own tolerance:

  raster   renderer page vs the Skia raster of the document (the visual reference of LitoPDF). Different rasterizers:
           anti-aliasing, glyph hinting (DirectWrite on Windows, FreeType on Linux) and the pixel snapping of thin
           rules move edges by up to 2 px at 150 DPI, so the tolerance is wide. Catches what a reader sees at a glance:
           missing text, watermark or rules, a lost transparency, a wrong page size or page count.
  parity   renderer page vs the same renderer's page of the Skia-writer PDF. Same rasterizer, so only the PDF content
           differs: a changed or missing glyph, text moved by 1 pt, a missing thin rule, a wrong colour or alpha.

Algorithm (per page, RGB composited on white, the two images cropped to their common size):
  1. Envelope distance with radius r: a pixel of one image matches when each channel lies within the minimum and maximum
     of that channel over the (2r+1) x (2r+1) neighbourhood of the same position in the other image; its distance is how
     far it lies outside. Checked both ways, the larger distance counts. Absorbs anti-aliasing and shifts up to r pixels.
  2. A pixel differs when its distance exceeds the channel threshold T.
  3. Blob: a differing pixel whose 2 x 2 block differs completely is a core pixel. Cross-renderer noise is one pixel wide
     (glyph edges, stems snapped to the other pixel column), a defect is an area. The blob size is the largest number of
     core pixels in any 12 x 12 window (at 150 DPI 12 px = 5.8 pt, about one glyph).
  4. The page fails when the blob size exceeds MaxBlob or the share of differing pixels exceeds MaxShare.

Writes results.json (one entry per check, page and renderer) and, for every failed page, <renderer>/<doc>.page-NNN
.expected.png, .actual.png and .diff.png (reference faded to grey, differing pixels orange, core pixels red).
"""

import json
import pathlib
import sys

import numpy as np
from PIL import Image

WINDOW = 12

# Calibrated in December 2026 at 150 DPI on the golden documents, Windows and Linux references, and on the self-test
# mutations (see CONTRIBUTING.md, Rendering comparison). Golden maxima: raster blob 12 (PDFium snaps a 1 pt rule to two
# full pixel rows), share 0.14 %; parity blob 0, share 0.028 %. Smallest self-test blob caught by parity: 5.
CHECKS = {
    "raster": {"radius": 2, "threshold": 48, "max_blob": 24, "max_share": 0.005},
    "parity": {"radius": 1, "threshold": 24, "max_blob": 2, "max_share": 0.0005},
}

# Investigated renderer behaviour that a check must tolerate on one page of one document, with the reason. Keep it short:
# every entry weakens the check of that page in that renderer.
KNOWN_DIFFERENCES = {
    # The own writer embeds the drawing of the Canvas element as an image (docs/adr/0001-own-pdf-writer.md), the Skia writer
    # as vector paths. PDFium snaps the destination rectangle of an image to whole device pixels, so the chart moves by
    # up to 1 px against the vector drawing (blob 12 at 150 DPI, 0 at 144 DPI); poppler and pdf.js place it exactly.
    # The chart is alone on page 2 of the images document, so the images and text of page 1 keep the full tolerance.
    ("pdfium", "images", "parity", 2): {"max_blob": 24, "reason": "PDFium snaps images to whole pixels (Canvas element)"},
    # Page 2 of vector-primitives holds what the Skia-writer reference cannot draw like Skia's raster: SKPDF writes repeated
    # and reflected gradients as PostScript calculator functions (type 4) of its own, which pdf.js draws as other colours
    # and every renderer samples differently at the hard period edges; poppler also ignores the paint alpha of SKPDF's
    # gradient under opacity. The own writer's page matches Skia's raster in all three renderers (the raster check keeps
    # its full tolerance there); only the parity reference is off. Page 1 keeps the full parity tolerance.
    ("poppler", "vector-primitives", "parity", 2): {"max_blob": 144, "max_share": 0.10, "reason": "SKPDF periodic gradients (type 4) and gradient alpha"},
    ("pdfium", "vector-primitives", "parity", 2): {"max_blob": 144, "max_share": 0.10, "reason": "SKPDF periodic gradients (type 4) and gradient alpha"},
    ("pdfjs", "vector-primitives", "parity", 2): {"max_blob": 144, "max_share": 0.10, "reason": "SKPDF periodic gradients (type 4) and gradient alpha"},
    # The dotted borders of box-appearance: the own writer strokes them with a dash pattern of zero-length dashes and round
    # caps ([0 6] 0 d, 1 J), SKPDF bakes the dashes into geometry and writes no d operator. PDFium places the dots of a
    # dash pattern differently along a closed path (they shift by up to half a gap around the corners), so its drawing of
    # the own PDF differs from its drawing of SKPDF's dots; poppler and pdf.js draw both alike, and PDFium's drawing of the
    # own PDF passes the raster check against Skia with the full tolerance (blob 22). Only the dots differ (blob 47,
    # share 0.11 %), so the limit is raised just above that.
    ("pdfium", "box-appearance", "parity", 1): {"max_blob": 64, "max_share": 0.0015, "reason": "PDFium places the dots of a dash pattern differently from SKPDF's baked dots"},
}


def load(path):
    rgba = np.asarray(Image.open(path).convert("RGBA"), dtype=np.float32)
    alpha = rgba[..., 3:4] / 255.0
    return np.rint(rgba[..., :3] * alpha + 255.0 * (1.0 - alpha)).astype(np.int16)


def envelope(image, radius):
    height, width = image.shape[:2]
    padded = np.pad(image, ((radius, radius), (radius, radius), (0, 0)), mode="edge")
    low = high = None
    for dy in range(2 * radius + 1):
        for dx in range(2 * radius + 1):
            window = padded[dy:dy + height, dx:dx + width]
            low = window if low is None else np.minimum(low, window)
            high = window if high is None else np.maximum(high, window)
    return low, high


def outside(image, low, high):
    return np.maximum(np.maximum(low - image, image - high), 0).max(axis=2)


def window_max(mask, size):
    if mask.shape[0] < size or mask.shape[1] < size:
        return int(mask.sum())
    sums = np.pad(mask.astype(np.int32), ((1, 0), (1, 0))).cumsum(0).cumsum(1)
    windows = sums[size:, size:] - sums[:-size, size:] - sums[size:, :-size] + sums[:-size, :-size]
    return int(windows.max())


def compare(expected, actual, radius, threshold):
    height, width = min(expected.shape[0], actual.shape[0]), min(expected.shape[1], actual.shape[1])
    expected, actual = expected[:height, :width], actual[:height, :width]
    low_e, high_e = envelope(expected, radius)
    low_a, high_a = envelope(actual, radius)
    distance = np.maximum(outside(expected, low_a, high_a), outside(actual, low_e, high_e))
    differing = distance > threshold
    core = np.zeros_like(differing)
    core[:-1, :-1] = differing[:-1, :-1] & differing[1:, :-1] & differing[:-1, 1:] & differing[1:, 1:]
    return expected, actual, differing, core


def diff_image(expected, differing, core):
    luminance = expected @ np.array([0.299, 0.587, 0.114])
    faded = (255 - (255 - luminance) / 4).astype(np.uint8)
    picture = np.repeat(faded[..., None], 3, axis=2)
    picture[differing] = (255, 170, 60)
    picture[core] = (230, 0, 0)
    return Image.fromarray(picture)


def page_pairs(directory):
    return sorted(directory.glob("page-*.png")) if directory.exists() else []


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8")) if path.exists() else None


def main():
    reference_dir, renders_dir, parity_dir, output_dir = (pathlib.Path(p) for p in sys.argv[1:5])
    dpi = int(sys.argv[5])
    renderers = sys.argv[6:]
    size_tolerance = 72.0 / dpi + 0.01  # the reference truncates the page size to whole pixels
    results = []

    def add(renderer, document, check, page, status, detail, **metrics):
        results.append({"renderer": renderer, "document": document, "check": check, "page": page,
                        "status": status, "detail": detail, **metrics})

    for renderer in renderers:
        for info_path in sorted((renders_dir / renderer).glob("*/info.json")):
            info = read_json(info_path)
            document = info["document"]
            base = document.split("~")[0]
            manifest = read_json(reference_dir / base / "pages.json")
            parity_info = read_json(parity_dir / renderer / base / "info.json")
            if manifest is None:
                add(renderer, document, "pages", None, "error", f"no Skia reference of '{base}'")
                continue
            if info["error"]:
                add(renderer, document, "pages", None, "fail", f"{renderer} cannot render the document: {info['error']}")
                continue

            # page count and page sizes as the renderer reads them
            problems = []
            if info["pageCount"] != manifest["pageCount"]:
                problems.append(f"{info['pageCount']} pages, the Skia reference has {manifest['pageCount']}")
            for index, (page, expected) in enumerate(zip(info["pages"], manifest["pages"])):
                width, height = expected["width"] * 72.0 / dpi, expected["height"] * 72.0 / dpi
                if abs(page["widthPt"] - width) > size_tolerance or abs(page["heightPt"] - height) > size_tolerance:
                    problems.append(f"page {index + 1} is {page['widthPt']:.2f} x {page['heightPt']:.2f} pt, the reference "
                                    f"{width:.2f} x {height:.2f} pt")
                if page.get("warnings"):
                    problems.append(f"page {index + 1}: {renderer} warnings: {page['warnings'][:300]}")
            if info.get("documentWarnings"):
                problems.append(f"{renderer} warnings: {info['documentWarnings'][:300]}")
            add(renderer, document, "pages", None, "fail" if problems else "pass",
                "; ".join(problems) if problems else f"{info['pageCount']} pages, sizes and renderer messages ok",
                pageCount=info["pageCount"])

            actual_pages = page_pairs(info_path.parent)
            for check, references in (("raster", reference_dir / base), ("parity", parity_dir / renderer / base)):
                tolerance = dict(CHECKS[check])
                if check == "parity" and (parity_info is None or parity_info["error"]):
                    add(renderer, document, check, None, "error",
                        f"no {renderer} rendering of the Skia-writer PDF of '{base}'"
                        + (f": {parity_info['error']}" if parity_info and parity_info["error"] else ""))
                    continue
                for actual_path in actual_pages:
                    expected_path = references / actual_path.name
                    page = int(actual_path.stem.split("-")[1])
                    if not expected_path.exists():
                        add(renderer, document, check, page, "fail", f"{expected_path.name}: no reference page")
                        continue
                    known = KNOWN_DIFFERENCES.get((renderer, base, check, page))
                    page_tolerance = dict(tolerance, **{k: v for k, v in (known or {}).items() if k != "reason"})
                    expected, actual = load(expected_path), load(actual_path)
                    if abs(expected.shape[0] - actual.shape[0]) > 1 or abs(expected.shape[1] - actual.shape[1]) > 1:
                        add(renderer, document, check, page, "fail",
                            f"page {page}: {actual.shape[1]} x {actual.shape[0]} px, reference {expected.shape[1]} x {expected.shape[0]} px")
                        continue
                    expected, actual, differing, core = compare(expected, actual, page_tolerance["radius"], page_tolerance["threshold"])
                    share = float(differing.mean())
                    blob = window_max(core, WINDOW)
                    failed = blob > page_tolerance["max_blob"] or share > page_tolerance["max_share"]
                    detail = (f"page {page}: {share:.4%} differing (limit {page_tolerance['max_share']:.2%}), "
                              f"blob {blob} (limit {page_tolerance['max_blob']})" + (f"; known difference: {known['reason']}" if known else ""))
                    files = None
                    if failed:
                        target = output_dir / renderer
                        target.mkdir(parents=True, exist_ok=True)
                        stem = f"{document}.{check}.page-{page:03d}"
                        Image.fromarray(expected.astype(np.uint8)).save(target / f"{stem}.expected.png")
                        Image.fromarray(actual.astype(np.uint8)).save(target / f"{stem}.actual.png")
                        diff_image(expected, differing, core).save(target / f"{stem}.diff.png")
                        files = f"{renderer}/{stem}.diff.png"
                    add(renderer, document, check, page, "fail" if failed else "pass", detail,
                        share=share, blob=blob, diff=files)
            print(f"{renderer} {document}: " + ", ".join(
                f"{r['check']}{'' if r['page'] is None else ' p' + str(r['page'])} {r['status']}"
                for r in results if r["renderer"] == renderer and r["document"] == document), flush=True)

    output_dir.mkdir(parents=True, exist_ok=True)
    (output_dir / "results.json").write_text(json.dumps({"dpi": dpi, "window": WINDOW, "checks": CHECKS, "results": results},
                                                        indent=2), encoding="utf-8")


if __name__ == "__main__":
    main()
