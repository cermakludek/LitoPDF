// pdf.js renderer of the rendering comparison (scripts/render-compare.ps1), run with --network none.
//
//   node render.mjs <pdf dir> <reference dir> <output dir> <dpi>
//
// For every <name>.pdf the number of pages to render is the number of reference pages in <reference dir>/<name>/pages.json
// (heavy documents: the first pages only). Writes <output dir>/<name>/page-NNN.png and <output dir>/<name>/info.json (page
// count, size of every rendered page in points, warnings, error), like render.py of the poppler and PDFium renderers.
//
// pdf.js runs in Node with the legacy build and the @napi-rs/canvas backend it supports. The standard font data, the CMaps
// and the WebAssembly decoders come from the installed pdfjs-dist package, never from the network. In Node pdf.js cannot use
// the FontFace API, so it draws glyphs as paths from its own parse of the embedded font program (disableFontFace); Firefox
// hands the same parsed font to its font rasterizer. Glyph shapes and positions are therefore pdf.js's own.
import fs from "node:fs";
import path from "node:path";
import { createRequire } from "node:module";
import { getDocument, version, build, VerbosityLevel } from "pdfjs-dist/legacy/build/pdf.mjs";

const [pdfDir, referenceDir, outputDir, dpiText] = process.argv.slice(2);
const dpi = Number.parseInt(dpiText, 10);
const packageDir = path.dirname(createRequire(import.meta.url).resolve("pdfjs-dist/package.json")) + "/";
const canvasVersion = JSON.parse(fs.readFileSync(path.dirname(createRequire(import.meta.url).resolve("@napi-rs/canvas/package.json")) + "/package.json", "utf8")).version;
const versionText = `pdf.js ${version} (${build}), @napi-rs/canvas ${canvasVersion}, Node ${process.version}`;
console.log(versionText);
fs.mkdirSync(outputDir, { recursive: true });
fs.writeFileSync(path.join(outputDir, "version.txt"), versionText);

// pdf.js reports problems (unknown fonts, broken streams) through console.log with "Warning:"; keep them per document
let warnings = [];
const log = console.log;
console.log = (...items) => {
  const text = items.join(" ");
  if (/^Warning:|^Info:/.test(text)) warnings.push(text);
  else log(...items);
};

for (const file of fs.readdirSync(pdfDir).filter(f => f.toLowerCase().endsWith(".pdf")).sort()) {
  const name = file.slice(0, -4);
  // a self-test mutation <document>~<mutation> is compared with the reference of <document>
  const manifest = path.join(referenceDir, name.split("~")[0], "pages.json");
  const pages = fs.existsSync(manifest) ? JSON.parse(fs.readFileSync(manifest, "utf8")).pages.length : 1;
  const out = path.join(outputDir, name);
  fs.mkdirSync(out, { recursive: true });
  const info = { document: name, renderer: "pdfjs", dpi, pageCount: null, pages: [], error: null };
  warnings = [];

  let loadingTask = null;
  try {
    loadingTask = getDocument({
      data: new Uint8Array(fs.readFileSync(path.join(pdfDir, file))),
      cMapUrl: packageDir + "cmaps/",
      cMapPacked: true,
      standardFontDataUrl: packageDir + "standard_fonts/",
      wasmUrl: packageDir + "wasm/",
      iccUrl: packageDir + "iccs/",
      isEvalSupported: false,
      stopAtErrors: false,
      verbosity: VerbosityLevel.WARNINGS,
    });
    const document = await loadingTask.promise;
    info.pageCount = document.numPages;

    for (let number = 1; number <= Math.min(pages, document.numPages); number++) {
      const pageWarnings = warnings.length;
      const page = await document.getPage(number);
      const size = page.getViewport({ scale: 1 });
      const viewport = page.getViewport({ scale: dpi / 72 });
      // floor like the Skia reference, which truncates the page size in pixels
      const { canvas, context } = document.canvasFactory.create(Math.floor(viewport.width), Math.floor(viewport.height));
      await page.render({ canvasContext: context, canvas, viewport }).promise;
      fs.writeFileSync(path.join(out, `page-${String(number).padStart(3, "0")}.png`), canvas.toBuffer("image/png"));
      info.pages.push({ widthPt: size.width, heightPt: size.height, warnings: warnings.slice(pageWarnings).join("\n") });
      page.cleanup();
    }
  } catch (error) {
    info.error = `${error?.name ?? "Error"}: ${error?.message ?? error}`;
  } finally {
    if (loadingTask) await loadingTask.destroy();
  }

  info.documentWarnings = warnings.join("\n");
  fs.writeFileSync(path.join(out, "info.json"), JSON.stringify(info, null, 2));
  log(`pdfjs ${name}: ${info.pages.length} page(s) of ${info.pageCount}` + (info.error ? `, ERROR ${info.error}` : ""));
}
