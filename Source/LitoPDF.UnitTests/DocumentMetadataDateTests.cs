using System;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Infrastructure;
using LitoPDF.UnitTests.TestEngine;
using NUnit.Framework;

namespace LitoPDF.UnitTests
{
    [TestFixture]
    public class DocumentMetadataDateTests
    {
        private static IDocument CreateDocument(DocumentMetadata metadata)
        {
            return Document
                .Create(document => document.Page(page => page.Content().Text("Metadata")))
                .WithMetadata(metadata);
        }

        private static string InfoDate(RenderedPdf pdf, string key)
        {
            var match = Regex.Match(pdf.RawText, @"/" + key + @" \((D:[^)]*)\)");
            match.Success.Should().BeTrue($"the Info dictionary has /{key}");
            return match.Groups[1].Value;
        }

        [Test]
        public void UtcDate_IsWrittenWithZeroOffset()
        {
            var date = new DateTime(2026, 12, 10, 13, 5, 9, DateTimeKind.Utc);
            var pdf = RenderedPdf.Render(CreateDocument(new DocumentMetadata { CreationDate = date, ModifiedDate = date }));

            InfoDate(pdf, "CreationDate").Should().Be("D:20261210130509+00'00'");
            InfoDate(pdf, "ModDate").Should().Be("D:20261210130509+00'00'");
        }

        [Test]
        public void UnspecifiedDate_IsTakenAsUtc()
        {
            var date = new DateTime(2026, 7, 10, 13, 5, 9, DateTimeKind.Unspecified);
            var pdf = RenderedPdf.Render(CreateDocument(new DocumentMetadata { CreationDate = date, ModifiedDate = date }));

            InfoDate(pdf, "CreationDate").Should().Be("D:20260710130509+00'00'");
        }

        [Test]
        public void LocalDate_IsWrittenWithTheOffsetOfItsTimeZone()
        {
            var date = new DateTime(2026, 7, 10, 13, 5, 9, DateTimeKind.Local);
            var offset = TimeZoneInfo.Local.GetUtcOffset(date);
            var pdf = RenderedPdf.Render(CreateDocument(new DocumentMetadata { CreationDate = date, ModifiedDate = date }));

            InfoDate(pdf, "CreationDate").Should().Be(PdfDate.Format(new DateTimeOffset(date)));
            InfoDate(pdf, "CreationDate").Should().EndWith($"{(offset < TimeSpan.Zero ? '-' : '+')}{offset.Duration().Hours:00}'{offset.Duration().Minutes:00}'");
        }

        [Test]
        public void CreationAndModifiedDate_AreWrittenIndependently()
        {
            var created = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
            var modified = new DateTime(2026, 12, 10, 13, 5, 9, DateTimeKind.Utc);
            var pdf = RenderedPdf.Render(CreateDocument(new DocumentMetadata { CreationDate = created, ModifiedDate = modified }));

            InfoDate(pdf, "CreationDate").Should().Be("D:20200102030405+00'00'");
            InfoDate(pdf, "ModDate").Should().Be("D:20261210130509+00'00'");
        }

        [TestCase(0, 0, "+00'00'")]
        [TestCase(1, 0, "+01'00'")]
        [TestCase(2, 0, "+02'00'")]
        [TestCase(5, 30, "+05'30'")]
        [TestCase(-5, 0, "-05'00'")]
        [TestCase(-9, -30, "-09'30'")]
        public void Format_FollowsIso32000DateFormat(int hours, int minutes, string expectedZone)
        {
            var date = new DateTimeOffset(2026, 12, 10, 13, 5, 9, new TimeSpan(hours, minutes, 0));

            PdfDate.Format(date).Should().Be("D:20261210130509" + expectedZone);
        }

        [Test]
        public void Format_KeepsTheWallClockOfTheGivenOffset()
        {
            var utc = new DateTimeOffset(2026, 12, 10, 12, 5, 9, TimeSpan.Zero);
            var plusOne = utc.ToOffset(TimeSpan.FromHours(1));

            PdfDate.Format(utc).Should().Be("D:20261210120509+00'00'");
            PdfDate.Format(plusOne).Should().Be("D:20261210130509+01'00'");
        }

        [Test]
        public void PatchInfoDates_DoesNotChangeTheLengthOfThePdf()
        {
            var date = new DateTime(2026, 12, 10, 13, 5, 9, DateTimeKind.Utc);
            var pdf = RenderedPdf.Render(CreateDocument(new DocumentMetadata { CreationDate = date, ModifiedDate = date }));

            // PdfPig reads the document through its cross-reference table, so a broken offset would fail here.
            pdf.PageCount.Should().Be(1);
        }

        [Test]
        public void DefaultDates_AreUtcAndCloseToNow()
        {
            var before = DateTime.UtcNow;
            var metadata = DocumentMetadata.Default;

            metadata.CreationDate.Kind.Should().Be(DateTimeKind.Utc);
            metadata.CreationDate.Should().BeOnOrAfter(before).And.BeOnOrBefore(DateTime.UtcNow);
            metadata.ModifiedDate.Kind.Should().Be(DateTimeKind.Utc);
        }
    }
}
