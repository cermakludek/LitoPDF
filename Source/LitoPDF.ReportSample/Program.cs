using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.FontSubset.Glue;
using LitoPDF.ReportSample;
using LitoPDF.ReportSample.Layouts;

var model = DataSource.GetReport();
var report = new StandardReport(model);
FontManager.RegisterSubsetCallback(BuiltInFontSubsetting.Callback);
report.GeneratePdf("out.pdf");
