using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using LitoPDF.Drawing;
using LitoPDF.Drawing.Exceptions;
using LitoPDF.Fluent;
using LitoPDF.Pdf.Content;
using LitoPDF.Pdf.Metadata;
using LitoPDF.Pdf.Objects;
using LitoPDF.Pdf.Reading;
using LitoPDF.Pdf.Security;

namespace LitoPDF.Pdf.Merging
{
    /// <summary>
    /// Writes the output of a <see cref="PdfMerge"/> (WI-07357, docs/adr/0002-importing-existing-pdfs.md): the selected
    /// pages of every part in order, each with its boxes, rotation, resources, contents and (optionally) annotations;
    /// layers drawn under or over pages as Form XObjects; form fields flattened; the outlines of the parts; a new Info
    /// dictionary and XMP metadata. Pages are written as they are copied; the page tree and the catalog come last.
    /// </summary>
    internal sealed class PdfMergeWriter
    {
        private readonly PdfMerge _merge;
        private readonly Dictionary<PdfSource, PdfImporter> _importers = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<(PdfSource Source, int Page), (PdfReference Form, PdfRectangle Box)> _layerForms = new();
        private readonly List<PdfReference> _pages = [];
        private readonly PdfOutline _outline = new();

        private readonly ObjectPool _pool;
        private readonly PdfReference _pagesReference;

        internal PdfMergeWriter(PdfMerge merge, ObjectPool pool, PdfReference pagesReference)
        {
            _merge = merge;
            _pool = pool;
            _pagesReference = pagesReference;
        }

        internal int Finish(DocumentMetadata metadata, PdfEncryptor? encryptor)
        {
            var writer = _pool.Writer;

            if (_pages.Count == 0)
                throw new InvalidOperationException("The merge selects no pages.");

            writer.WriteObject(_pagesReference, new PdfDictionary()
                .SetName("Type", "Pages")
                .Set("Kids", new PdfArray(_pages))
                .Set("Count", new PdfInteger(_pages.Count)));

            var info = InfoValues(metadata);
            var catalog = new PdfDictionary()
                .SetName("Type", "Catalog")
                .Set("Pages", _pagesReference);

            if (!_outline.IsEmpty)
                catalog.Set("Outlines", _outline.Write(writer)).SetName("PageMode", "UseOutlines");

            catalog
                .Set("Metadata", writer.WriteStream(
                    new PdfDictionary().SetName("Type", "Metadata").SetName("Subtype", "XML"),
                    XmpPacket.Build(info)))
                .Set("Lang", info.Language == null ? null : PdfString.FromText(info.Language))
                .Set("Extensions", encryptor == null ? null : PdfEncryptor.Extensions());

            var catalogReference = writer.WriteObject(catalog);
            var infoReference = writer.WriteObject(BuildInfo(info));
            writer.Finish(catalogReference, infoReference);
            return _pages.Count;
        }

        #region Parts and pages

        private PdfImporter Importer(PdfSource source)
        {
            if (!_importers.TryGetValue(source, out var importer))
            {
                importer = new PdfImporter(source.Open(), _pool);
                _importers[source] = importer;
            }

            return importer;
        }

        internal void WritePart(PdfMerge.Part part)
        {
            var importer = Importer(part.Source);
            var reader = importer.Reader;
            var selected = part.Pages.Resolve(reader.Pages.Count, part.Source.Name);

            if (selected.Count == 0)
                return;

            // every selected page gets its number first, so links between pages of the part can point forward
            var references = new List<PdfReference>(selected.Count);
            foreach (var pageNumber in selected)
            {
                var reference = _pool.Writer.Reserve();
                references.Add(reference);

                if (reader.Pages[pageNumber - 1].Reference is { } source)
                    importer.PageMap.TryAdd(source.Number, reference);
            }

            var level = 1;
            if (part.Bookmark != null)
            {
                var first = reader.Pages[selected[0] - 1];
                var box = PageBox(reader, first);
                _outline.Add(part.Bookmark, 1, references[0], box.Left, box.Top);
                level = 2;
            }

            for (var i = 0; i < selected.Count; i++)
                WritePage(importer, reader.Pages[selected[i] - 1], references[i]);

            if (_merge.KeepOutlinesValue)
                CopyOutline(importer, level);
        }

        private void WritePage(PdfImporter importer, PdfFileReader.SourcePage page, PdfReference reference)
        {
            var reader = importer.Reader;
            var source = page.Dictionary;
            var outputIndex = _pages.Count + 1;

            var dictionary = new PdfDictionary()
                .SetName("Type", "Page")
                .Set("Parent", _pagesReference)
                .Set("MediaBox", importer.Copy(page.MediaBox))
                .Set("CropBox", page.CropBox == null ? null : importer.Copy(page.CropBox));

            foreach (var key in new[] { "BleedBox", "TrimBox", "ArtBox", "UserUnit", "Group" })
            {
                var value = importer.Copy(source[key]);
                if (value is not PdfNull)
                    dictionary.Set(key, value);
            }

            if (page.Rotate != 0)
                dictionary.Set("Rotate", new PdfInteger(page.Rotate));

            // annotations, and the widget appearances to flatten into the content
            var drawings = new List<(PdfReference Form, PdfMatrix Matrix)>();
            var annotations = CopyAnnotations(importer, source, reference, drawings);

            var underlays = LayersFor(_merge.UnderlaysValue, outputIndex);
            var overlays = LayersFor(_merge.OverlaysValue, outputIndex);
            var contents = CopyContents(importer, source["Contents"]);

            if (drawings.Count == 0 && underlays.Count == 0 && overlays.Count == 0)
            {
                dictionary
                    .Set("Resources", page.Resources == null ? new PdfDictionary() : importer.Copy(page.Resources))
                    .Set("Contents", contents.Count == 0 ? null : contents.Count == 1 ? contents[0] : new PdfArray(contents));
            }
            else
            {
                var resources = CopyResourcesDirect(importer, page.Resources);
                var xobjects = resources["XObject"] as PdfDictionary ?? new PdfDictionary();
                resources.Set("XObject", xobjects);
                var target = PageBox(reader, page);

                var before = new PdfByteBuffer(256);
                foreach (var (form, box) in underlays)
                    DrawLayer(before, xobjects, form, box, target);
                before.Append("q\n");

                var after = new PdfByteBuffer(256);
                after.Append("Q\n");
                foreach (var (form, box) in overlays)
                    DrawLayer(after, xobjects, form, box, target);
                foreach (var (form, matrix) in drawings)
                    DrawForm(after, xobjects, form, matrix);

                var allContents = new PdfArray();
                allContents.Add(_pool.Write(new PdfDictionary(), before.ToArray()));
                foreach (var content in contents)
                    allContents.Add(content);
                allContents.Add(_pool.Write(new PdfDictionary(), after.ToArray()));

                dictionary
                    .Set("Resources", resources)
                    .Set("Contents", allContents);
            }

            dictionary.Set("Annots", annotations.Count == 0 ? null : new PdfArray(annotations));
            _pool.Writer.WriteObject(reference, dictionary);
            _pages.Add(reference);
        }

        /// <summary>The page's content streams in the output (a single stream or the items of an array).</summary>
        private static List<PdfObject> CopyContents(PdfImporter importer, PdfObject? contents)
        {
            var result = new List<PdfObject>();

            // an array of streams, given directly or by reference
            if (importer.Reader.Resolve(contents) is PdfArray items)
            {
                foreach (var item in items.Items)
                {
                    if (importer.Copy(item) is PdfReference stream)
                        result.Add(stream);
                }

                return result;
            }

            if (importer.Copy(contents) is PdfReference single)
                result.Add(single);

            return result;
        }

        /// <summary>
        /// The page's resources as a direct dictionary whose <c>/XObject</c> is a direct dictionary too, so names can be added
        /// for this page alone; every resource in them is copied (shared) as usual.
        /// </summary>
        private static PdfDictionary CopyResourcesDirect(PdfImporter importer, PdfObject? resources)
        {
            var result = new PdfDictionary();

            if (importer.Reader.Resolve(resources) is not PdfDictionary source)
                return result;

            foreach (var (key, value) in source.Entries)
            {
                if (key == "XObject" && importer.Reader.Resolve(value) is PdfDictionary xobjects)
                {
                    var copy = new PdfDictionary();
                    foreach (var (name, xobject) in xobjects.Entries)
                    {
                        var copied = importer.Copy(xobject);
                        if (copied is not PdfNull)
                            copy.Set(name, copied);
                    }

                    result.Set(key, copy);
                    continue;
                }

                var item = importer.Copy(value);
                if (item is not PdfNull)
                    result.Set(key, item);
            }

            return result;
        }

        private static string FreeName(PdfDictionary xobjects, string prefix)
        {
            for (var i = 1; ; i++)
            {
                var name = prefix + i.ToString(CultureInfo.InvariantCulture);
                if (xobjects[name] == null)
                    return name;
            }
        }

        /// <summary>A layer placed with the lower-left corner of its page's box on the lower-left corner of the target page's box, unscaled.</summary>
        private static void DrawLayer(PdfByteBuffer content, PdfDictionary xobjects, PdfReference form, PdfRectangle layerBox, PdfRectangle target)
        {
            DrawForm(content, xobjects, form, PdfMatrix.Translation(target.Left - layerBox.Left, target.Bottom - layerBox.Bottom));
        }

        private static void DrawForm(PdfByteBuffer content, PdfDictionary xobjects, PdfReference form, PdfMatrix matrix)
        {
            var name = FreeName(xobjects, "LitoX");
            xobjects.Set(name, form);

            content.Append("q ")
                .AppendReal(matrix.A, 6).Space().AppendReal(matrix.B, 6).Space()
                .AppendReal(matrix.C, 6).Space().AppendReal(matrix.D, 6).Space()
                .AppendReal(matrix.E, 4).Space().AppendReal(matrix.F, 4)
                .Append(" cm ");
            new PdfName(name).WriteTo(content);
            content.Append(" Do Q\n");
        }

        private static PdfRectangle PageBox(PdfFileReader reader, PdfFileReader.SourcePage page) =>
            PdfRectangle.From(reader, page.CropBox) ?? PdfRectangle.From(reader, page.MediaBox) ?? new PdfRectangle(0, 0, 612, 792);

        #endregion

        #region Layers

        private List<(PdfReference Form, PdfRectangle Box)> LayersFor(IReadOnlyList<PdfLayer> layers, int outputPage)
        {
            var result = new List<(PdfReference, PdfRectangle)>();

            foreach (var layer in layers)
            {
                if (layer.Pages != null && !layer.Pages.Contains(outputPage))
                    continue;

                var importer = Importer(layer.Source);
                var sourcePage = layer.Mode == PdfLayer.LayerMode.Repeat ? layer.Page : outputPage;

                if (sourcePage < 1 || sourcePage > importer.Reader.Pages.Count)
                {
                    if (layer.Mode == PdfLayer.LayerMode.Repeat)
                        throw new ArgumentException($"The layer '{layer.Source.Name}' has {importer.Reader.Pages.Count} page(s); page {sourcePage} does not exist.");

                    continue;
                }

                result.Add(LayerForm(layer.Source, importer, sourcePage));
            }

            return result;
        }

        /// <summary>
        /// A page of a layer source as a Form XObject (ISO 32000-1 section 8.10): its box as <c>/BBox</c>, its resources, its
        /// transparency group, and its content (a single stream copied as it is, several streams decoded and joined).
        /// </summary>
        private (PdfReference, PdfRectangle) LayerForm(PdfSource source, PdfImporter importer, int pageNumber)
        {
            if (_layerForms.TryGetValue((source, pageNumber), out var known))
                return known;

            var reader = importer.Reader;
            var page = reader.Pages[pageNumber - 1];
            var box = PageBox(reader, page);

            var form = new PdfDictionary()
                .SetName("Type", "XObject")
                .SetName("Subtype", "Form")
                .Set("BBox", PdfArray.Reals(box.Left, box.Bottom, box.Right, box.Top))
                .Set("Resources", page.Resources == null ? new PdfDictionary() : importer.Copy(page.Resources));

            var group = importer.Copy(page.Dictionary["Group"]);
            if (group is not PdfNull)
                form.Set("Group", group);

            var streams = new List<PdfStreamObject>();
            var contents = reader.Resolve(page.Dictionary["Contents"]);
            if (contents is PdfStreamObject single)
                streams.Add(single);
            else if (contents is PdfArray array)
            {
                foreach (var item in array.Items)
                {
                    if (reader.Resolve(item) is PdfStreamObject stream)
                        streams.Add(stream);
                }
            }

            PdfReference reference;

            if (streams.Count == 1)
            {
                var copy = importer.CopyStreamDictionary(streams[0].Dictionary);
                foreach (var key in new[] { "Filter", "DecodeParms" })
                {
                    if (copy[key] is { } value)
                        form.Set(key, value);
                }

                reference = _pool.Write(form, streams[0].Data);
            }
            else
            {
                using var joined = new MemoryStream();
                foreach (var stream in streams)
                {
                    if (!PdfFilters.CanDecode(stream.Dictionary, reader.ResolveOrNull))
                        throw new PdfReadException($"A page of the layer '{source.Name}' has content streams with a filter LitoPDF cannot join (only FlateDecode, ASCIIHexDecode and ASCII85Decode).");

                    joined.Write(PdfFilters.Decode(stream.Dictionary, stream.Data, reader.ResolveOrNull));
                    joined.WriteByte((byte)'\n');
                }

                reference = _pool.WriteCompressed(form, joined.ToArray());
            }

            _layerForms[(source, pageNumber)] = (reference, box);
            return (reference, box);
        }

        #endregion

        #region Annotations

        private List<PdfObject> CopyAnnotations(PdfImporter importer, PdfDictionary page, PdfReference pageReference, List<(PdfReference, PdfMatrix)> drawings)
        {
            var result = new List<PdfObject>();
            var reader = importer.Reader;

            if (reader.Resolve(page["Annots"]) is not PdfArray annotations)
                return result;

            foreach (var item in annotations.Items)
            {
                if (reader.Resolve(item) is not PdfDictionary annotation)
                    continue;

                var subtype = (reader.Resolve(annotation["Subtype"]) as PdfName)?.Value;

                if (subtype == "Widget")
                {
                    if (_merge.FormFieldsValue == PdfFormFields.Flatten)
                        FlattenWidget(importer, annotation, drawings);
                    continue;
                }

                if (!_merge.KeepAnnotationsValue || subtype == "Popup")
                    continue;

                var copy = subtype == "Link" ? CopyLink(importer, annotation) : CopyAnnotation(importer, annotation);
                if (copy == null)
                    continue;

                copy.Set("P", pageReference);
                result.Add(_pool.Writer.WriteObject(copy));
            }

            return result;
        }

        /// <summary>Keys of an annotation that tie it to the source document's structure or to other annotations.</summary>
        private static readonly HashSet<string> DroppedAnnotationKeys = ["P", "Parent", "Popup", "IRT", "StructParent", "A", "Dest", "AA", "PA"];

        private static PdfDictionary CopyAnnotation(PdfImporter importer, PdfDictionary annotation)
        {
            var copy = new PdfDictionary();

            foreach (var (key, value) in annotation.Entries)
            {
                if (key is "P" or "Parent" or "Popup" or "IRT" or "StructParent" or "AA")
                    continue;

                var item = importer.Copy(value);
                if (item is not PdfNull)
                    copy.Set(key, item);
            }

            return copy;
        }

        /// <summary>
        /// A link annotation with its destination mapped to the output: a destination in a page that is copied points to the
        /// copy (named destinations are resolved to explicit ones); a link to a page that is not copied is left out. URI,
        /// remote GoTo and named actions are kept; JavaScript, Launch and other actions are left out.
        /// </summary>
        private PdfDictionary? CopyLink(PdfImporter importer, PdfDictionary annotation)
        {
            var reader = importer.Reader;
            var copy = new PdfDictionary();

            foreach (var (key, value) in annotation.Entries)
            {
                if (DroppedAnnotationKeys.Contains(key))
                    continue;

                var item = importer.Copy(value);
                if (item is not PdfNull)
                    copy.Set(key, item);
            }

            if (annotation["Dest"] is { } dest)
            {
                var mapped = MapDestination(importer, dest);
                if (mapped == null)
                    return null;

                copy.Set("Dest", mapped);
                return copy;
            }

            if (reader.Resolve(annotation["A"]) is not PdfDictionary action)
                return copy;

            switch ((reader.Resolve(action["S"]) as PdfName)?.Value)
            {
                case "GoTo":
                    var mapped = MapDestination(importer, action["D"]);
                    if (mapped == null)
                        return null;

                    copy.Set("A", new PdfDictionary().SetName("S", "GoTo").Set("D", mapped));
                    return copy;
                case "URI":
                case "GoToR":
                case "Named":
                    var copiedAction = new PdfDictionary();
                    foreach (var (key, value) in action.Entries)
                    {
                        if (key == "Next")
                            continue;

                        var item = importer.Copy(value);
                        if (item is not PdfNull)
                            copiedAction.Set(key, item);
                    }

                    copy.Set("A", copiedAction);
                    return copy;
                default:
                    return null;
            }
        }

        /// <summary>An explicit destination in the output for a destination of the source; null when its page is not copied.</summary>
        private static PdfArray? MapDestination(PdfImporter importer, PdfObject? destination)
        {
            var reader = importer.Reader;
            var resolved = reader.Resolve(destination);

            if (resolved is PdfString or PdfName)
                resolved = NamedDestinations.Find(reader, resolved);

            if (resolved is PdfDictionary dictionary)
                resolved = reader.Resolve(dictionary["D"]);

            if (resolved is not PdfArray { Count: > 0 } array || array.Items[0] is not PdfIndirect page)
                return null;

            if (!importer.PageMap.TryGetValue(page.Number, out var target))
                return null;

            var result = new PdfArray().Add(target);
            for (var i = 1; i < array.Count; i++)
            {
                var item = reader.Resolve(array.Items[i]);
                result.Add(item is PdfName or PdfInteger or PdfReal or PdfNull ? item : PdfNull.Instance);
            }

            return result;
        }

        /// <summary>
        /// Flattening of a widget (form field) annotation: its normal appearance (section 12.5.5; for a check box or radio
        /// button the state of <c>/AS</c>) is drawn into the page content as a Form XObject, placed by the algorithm of
        /// section 12.7.4.4 / 12.5.5 (the appearance box transformed by its matrix, fitted to <c>/Rect</c>). Hidden widgets
        /// and widgets without an appearance are left out.
        /// </summary>
        private static void FlattenWidget(PdfImporter importer, PdfDictionary annotation, List<(PdfReference, PdfMatrix)> drawings)
        {
            var reader = importer.Reader;
            var flags = PdfFilters.Integer(reader.Resolve(annotation["F"]), 0);

            // Hidden (bit 2) and NoView (bit 6)
            if ((flags & 2) != 0 || (flags & 32) != 0)
                return;

            if (reader.Resolve(annotation["AP"]) is not PdfDictionary appearances)
                return;

            var normal = reader.Resolve(appearances["N"]);

            if (normal is PdfDictionary states)
            {
                if (reader.Resolve(annotation["AS"]) is not PdfName state)
                    return;

                normal = reader.Resolve(states[state.Value]);
            }

            if (normal is not PdfStreamObject stream || PdfRectangle.From(reader, reader.Resolve(annotation["Rect"]) as PdfArray) is not { } rect)
                return;

            var bbox = PdfRectangle.From(reader, reader.Resolve(stream.Dictionary["BBox"]) as PdfArray);
            if (bbox == null)
                return;

            var matrix = PdfMatrix.Identity;
            if (reader.Resolve(stream.Dictionary["Matrix"]) is PdfArray { Count: 6 } m)
            {
                var values = m.Items.Select(x => Number(reader.Resolve(x))).ToArray();
                matrix = new PdfMatrix(values[0], values[1], values[2], values[3], values[4], values[5]);
            }

            var (left, bottom, right, top) = matrix.TransformBounds(bbox.Value.Left, bbox.Value.Bottom, bbox.Value.Width, bbox.Value.Height);
            if (right - left < 1e-6 || top - bottom < 1e-6)
                return;

            var scaleX = rect.Width / (right - left);
            var scaleY = rect.Height / (top - bottom);
            var placement = new PdfMatrix(scaleX, 0, 0, scaleY, rect.Left - left * scaleX, rect.Bottom - bottom * scaleY);

            // the appearance must be a Form XObject to be drawn with Do
            var dictionary = importer.CopyStreamDictionary(stream.Dictionary);
            dictionary.SetName("Type", "XObject").SetName("Subtype", "Form");
            drawings.Add((importer.Pool.Write(dictionary, stream.Data), placement));
        }

        internal static double Number(PdfObject? value) => value switch
        {
            PdfInteger integer => integer.Value,
            PdfReal real => real.Value,
            _ => 0
        };

        #endregion

        #region Outline

        /// <summary>
        /// The outline of a part: every item whose destination is a copied page, at its depth below the part's level; an item
        /// whose page is not copied is left out and its children move up.
        /// </summary>
        private void CopyOutline(PdfImporter importer, int baseLevel)
        {
            var reader = importer.Reader;

            if (reader.Resolve(reader.Catalog["Outlines"]) is not PdfDictionary outlines)
                return;

            var pagesByNumber = new Dictionary<int, PdfFileReader.SourcePage>();
            foreach (var page in reader.Pages)
            {
                if (page.Reference != null)
                    pagesByNumber.TryAdd(page.Reference.Number, page);
            }

            var visited = new HashSet<int>();
            Walk(outlines["First"], baseLevel, 0);

            void Walk(PdfObject? first, int level, int depth)
            {
                if (depth > 64)
                    return;

                var current = first;

                while (current is PdfIndirect reference && visited.Add(reference.Number))
                {
                    if (reader.Resolve(reference) is not PdfDictionary item)
                        return;

                    var childLevel = level;
                    var destination = item["Dest"] ?? (reader.Resolve(item["A"]) is PdfDictionary action && reader.Resolve(action["S"]) is PdfName { Value: "GoTo" } ? action["D"] : null);
                    var mapped = destination == null ? null : MapDestination(importer, destination);

                    if (mapped != null && mapped.Items[0] is PdfReference target)
                    {
                        var sourcePage = FindSourcePage(importer, target, pagesByNumber);
                        var box = sourcePage == null ? new PdfRectangle(0, 0, 612, 792) : PageBox(reader, sourcePage);
                        var x = box.Left;
                        var y = box.Top;

                        if (mapped.Count >= 4 && mapped.Items[1] is PdfName { Value: "XYZ" })
                        {
                            if (mapped.Items[2] is PdfInteger or PdfReal)
                                x = Number(mapped.Items[2]);
                            if (mapped.Items[3] is PdfInteger or PdfReal)
                                y = Number(mapped.Items[3]);
                        }

                        var title = reader.Resolve(item["Title"]) is PdfString text ? DecodeText(text.Bytes) : string.Empty;
                        _outline.Add(title, level, target, x, y);
                        childLevel = level + 1;
                    }

                    Walk(item["First"], childLevel, depth + 1);
                    current = item["Next"];
                }
            }
        }

        private static PdfFileReader.SourcePage? FindSourcePage(PdfImporter importer, PdfReference target, Dictionary<int, PdfFileReader.SourcePage> pages)
        {
            foreach (var (number, reference) in importer.PageMap)
            {
                if (reference.Equals(target) && pages.TryGetValue(number, out var page))
                    return page;
            }

            return null;
        }

        /// <summary>A text string (section 7.9.2.2): UTF-16BE or UTF-8 with a byte order mark, otherwise PDFDocEncoding (read as Latin-1).</summary>
        internal static string DecodeText(byte[] bytes)
        {
            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
                return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);

            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);

            return Encoding.Latin1.GetString(bytes);
        }

        #endregion

        #region Info

        private static XmpPacket.Values InfoValues(DocumentMetadata metadata) => new(
            Title: XmpPacket.CleanText(metadata.Title),
            Author: XmpPacket.CleanText(metadata.Author),
            Subject: XmpPacket.CleanText(metadata.Subject),
            Keywords: XmpPacket.CleanText(metadata.Keywords),
            Creator: XmpPacket.CleanText(metadata.Creator),
            Producer: XmpPacket.CleanText(metadata.Producer) ?? "LitoPDF",
            CreationDate: PdfDate.ToDateTimeOffset(metadata.CreationDate),
            ModifiedDate: PdfDate.ToDateTimeOffset(metadata.ModifiedDate),
            Language: metadata.Language,
            Conformance: PdfConformance.None,
            Properties: [.. metadata.XmpProperties ?? []]);

        private static PdfDictionary BuildInfo(XmpPacket.Values info)
        {
            return new PdfDictionary()
                .Set("Title", Text(info.Title))
                .Set("Author", Text(info.Author))
                .Set("Subject", Text(info.Subject))
                .Set("Keywords", Text(info.Keywords))
                .Set("Creator", Text(info.Creator))
                .Set("Producer", Text(info.Producer))
                .Set("CreationDate", Text(PdfDate.Format(info.CreationDate)))
                .Set("ModDate", Text(PdfDate.Format(info.ModifiedDate)));

            static PdfString? Text(string? value) => string.IsNullOrEmpty(value) ? null : PdfString.FromText(value);
        }

        #endregion
    }

    /// <summary>Entry of a merge: owns the writer, the encryption and the object pool of one output.</summary>
    internal static class PdfMergeOutput
    {
        /// <summary>Writes the merge to the stream; returns the number of pages.</summary>
        public static int Write(PdfMerge merge, Stream target)
        {
            var metadata = merge.MetadataValue ?? new DocumentMetadata();
            var conformance = metadata.EffectiveConformance;

            if (conformance != PdfConformance.None)
            {
                throw new InvalidOperationException(
                    $"A merged document cannot declare {conformance}: the imported pages are not checked or converted for PDF/A. " +
                    "Set DocumentMetadata.PdfConformance of the merge to None.");
            }

            if (merge.Parts.Count == 0)
                throw new InvalidOperationException("Nothing to merge: add at least one document or PDF.");

            var encryption = merge.EncryptionValue ?? metadata.Encryption;
            using var encryptor = encryption == null ? null : new PdfEncryptor(encryption);
            using var writer = new PdfFileWriter(target) { Compression = metadata.Compression, Encryptor = encryptor };
            using var pool = new ObjectPool(writer, metadata.Compression);

            writer.WriteHeader();
            var merger = new PdfMergeWriter(merge, pool, writer.Reserve());

            foreach (var part in merge.Parts)
                merger.WritePart(part);

            return merger.Finish(metadata, encryptor);
        }
    }

    /// <summary>A rectangle in PDF user space with left ≤ right and bottom ≤ top (section 7.9.5).</summary>
    internal readonly record struct PdfRectangle(double Left, double Bottom, double Right, double Top)
    {
        public double Width => Right - Left;
        public double Height => Top - Bottom;

        public static PdfRectangle? From(PdfFileReader reader, PdfArray? array)
        {
            if (array is not { Count: >= 4 })
                return null;

            var values = new double[4];
            for (var i = 0; i < 4; i++)
            {
                var item = reader.Resolve(array.Items[i]);
                if (item is not (PdfInteger or PdfReal))
                    return null;
                values[i] = PdfMergeWriter.Number(item);
            }

            return new PdfRectangle(Math.Min(values[0], values[2]), Math.Min(values[1], values[3]), Math.Max(values[0], values[2]), Math.Max(values[1], values[3]));
        }
    }

    /// <summary>Lookup of named destinations (section 12.3.2.3): the catalog's <c>/Dests</c> dictionary and the <c>/Dests</c> name tree.</summary>
    internal static class NamedDestinations
    {
        public static PdfObject? Find(PdfFileReader reader, PdfObject name)
        {
            var key = name switch
            {
                PdfString text => text.Bytes,
                PdfName pdfName => Encoding.UTF8.GetBytes(pdfName.Value),
                _ => null
            };

            if (key == null)
                return null;

            // PDF 1.1: a dictionary of names in the catalog
            if (reader.Resolve(reader.Catalog["Dests"]) is PdfDictionary dests && name is PdfName n && dests[n.Value] is { } byName)
                return reader.Resolve(byName);

            if (reader.Resolve(reader.Catalog["Names"]) is PdfDictionary names && reader.Resolve(names["Dests"]) is PdfDictionary tree)
                return FindInTree(reader, tree, key, 0);

            return null;
        }

        private static PdfObject? FindInTree(PdfFileReader reader, PdfDictionary node, byte[] key, int depth)
        {
            if (depth > 32)
                return null;

            if (reader.Resolve(node["Names"]) is PdfArray pairs)
            {
                for (var i = 0; i + 1 < pairs.Count; i += 2)
                {
                    if (reader.Resolve(pairs.Items[i]) is PdfString candidate && candidate.Bytes.AsSpan().SequenceEqual(key))
                        return reader.Resolve(pairs.Items[i + 1]);
                }
            }

            if (reader.Resolve(node["Kids"]) is PdfArray kids)
            {
                foreach (var kid in kids.Items)
                {
                    if (reader.Resolve(kid) is not PdfDictionary child)
                        continue;

                    // the limits of a node, when present, tell whether the key can be in it
                    if (reader.Resolve(child["Limits"]) is PdfArray { Count: 2 } limits
                        && reader.Resolve(limits.Items[0]) is PdfString low && reader.Resolve(limits.Items[1]) is PdfString high
                        && (key.AsSpan().SequenceCompareTo(low.Bytes) < 0 || key.AsSpan().SequenceCompareTo(high.Bytes) > 0))
                        continue;

                    var found = FindInTree(reader, child, key, depth + 1);
                    if (found != null)
                        return found;
                }
            }

            return null;
        }
    }
}
