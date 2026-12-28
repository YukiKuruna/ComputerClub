using Interfaces;
using ClosedXML.Excel;

namespace Desktop.Services;

public class ExcelExporter : IReportExporter
{
    const string Number = "#,##0.00;[Red](#,##0.00);0.00";
    static readonly XLColor Ink = XLColor.FromHtml("#151515");
    static readonly XLColor HeaderGray = XLColor.FromHtml("#303033");
    static readonly XLColor Pale = XLColor.FromHtml("#F1F1F2");

    static readonly XLColor Accent = XLColor.FromHtml("#D60E18");
    static readonly XLColor Line = XLColor.FromHtml("#C9C9CD");

    public void Export(Report report, string path)
    {
        using var book = new XLWorkbook();
        book.Style.Font.FontName = "Calibri";
        book.Style.Font.FontSize = 11;
        book.Style.Font.FontColor = Ink;
        book.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        string period = $"{report.From:dd.MM.yyyy} – {report.Until.AddDays(-1):dd.MM.yyyy}";
        IXLWorksheet Sheet(string title, params double[] widths)
        {
            var worksheet = book.Worksheets.Add(title);
            worksheet.ShowGridLines = false;

            if (title == "Итоги")
            {
                worksheet.SheetView.FreezeRows(2);
            }
            else
            {
                worksheet.SheetView.FreezeRows(4);
            }

            if (title == "Итоги")
            {
                worksheet.TabColor = Accent;
            }
            else
            {
                worksheet.TabColor = HeaderGray;
            }

            for (int columnIndex = 0; columnIndex < widths.Length; columnIndex++)
            {
                worksheet.Column(columnIndex + 1).Width = widths[columnIndex];
            }

            var band = worksheet.Range(1, 1, 1, widths.Length).Merge();
            band.Style.Fill.BackgroundColor = Ink;
            band.Style.Font.FontColor = XLColor.White;
            band.Style.Font.FontSize = 15;
            band.Style.Font.Bold = true;
            band.Style.Border.BottomBorder = XLBorderStyleValues.Medium;
            band.Style.Border.BottomBorderColor = Accent;
            worksheet.Row(1).Height = 32;
            worksheet.Cell(1, 1).Value = $"  КЛУБ    /    {title}";
            Note(worksheet, 2, widths.Length, $"  {period}      •      Данные на {report.Created:dd.MM.yyyy HH:mm}");
            worksheet.Row(3).Height = 7;
            worksheet.PageSetup.PaperSize = XLPaperSize.A4Paper;
            worksheet.PageSetup.Margins.Left = worksheet.PageSetup.Margins.Right = 0.3;
            worksheet.PageSetup.Margins.Top = worksheet.PageSetup.Margins.Bottom = 0.45;
            worksheet.PageSetup.CenterHorizontally = true;
            worksheet.PageSetup.PageOrientation = XLPageOrientation.Landscape;
            worksheet.PageSetup.FitToPages(1, 0);

            if (title != "Итоги")
            {
                worksheet.PageSetup.SetRowsToRepeatAtTop(1, 4);
            }

            return worksheet;
        }

        var main = Sheet("Итоги", 23, 17, 17, 18, 17, 18, 18);
        main.PageSetup.FitToPages(1, 1);
        Header(main, 4, "Выручка, ₽", "Оплаты, ₽", "Возвраты, ₽", "Средний чек, ₽", "Чеки", "Начато игр", "Игровые часы");
        Row(main, 5, report.Net, report.Paid, report.Returned, report.AverageCheck, report.Checks, report.Sessions,
            report.Load.Sum(zoneLoad => zoneLoad.Hours));
        main.Range("A5:D5").Style.NumberFormat.Format = Number;
        main.Cell("G5").Style.NumberFormat.Format = Number;
        main.Range("A5:G5").Style.Font.Bold = true;
        main.Row(5).Height = 26;
        Section(main, 7, "Зоны     /     Лидер по выручке: " + report.Leader);
        Header(main, 8, "Зона", "Мест", "Загрузка", "Оплаты, ₽", "Возвраты, ₽", "Выручка, ₽", "₽ на место");
        int row = 9;

        foreach (var zoneLoad in report.Load)
        {
            Row(main, row++, zoneLoad.Zone, zoneLoad.Places, zoneLoad.Percent / 100, zoneLoad.Paid, zoneLoad.Returned, zoneLoad.Net, zoneLoad.PerSeat);
        }

        if (row > 9)
        {
            main.Range(9, 3, row - 1, 3).Style.NumberFormat.Format = "0.0%";
            main.Range(9, 4, row - 1, 7).Style.NumberFormat.Format = Number;
            Bars(main, 9, row - 1, 6);
        }

        row++;
        Section(main, row++, "По дням недели");
        Header(main, row++, "День недели", "Дней", "Чеки", "Начато игр", "Игровые часы", "Выручка, ₽", "В среднем, ₽");
        int first = row;

        foreach (var weekRow in report.Week)
        {
            Row(main, row++, weekRow.Name, weekRow.Days, weekRow.Checks, weekRow.Sessions, weekRow.Hours, weekRow.Net, weekRow.Average);
        }

        main.Range(first, 5, row - 1, 7).Style.NumberFormat.Format = Number;
        Bars(main, first, row - 1, 6);
        row++;
        Section(main, row++, "Оплаты и возвраты");
        Header(main, row++, "Способ оплаты", "Чеки", "Оплаты, ₽", "Возвраты, ₽", "Выручка, ₽");

        foreach (var method in report.Money.GroupBy(operation => operation.Method))
        {
            Row(main, row, method.Key, method.Count(operation => operation.Amount > 0),
                method.Where(operation => operation.Amount > 0).Sum(operation => operation.Amount),
                -method.Where(operation => operation.Amount < 0).Sum(operation => operation.Amount), method.Sum(operation => operation.Amount));
            main.Range(row, 3, row, 5).Style.NumberFormat.Format = Number;
            row++;
        }

        if (report.Money.Count == 0)
        {
            Note(main, row++, 5, "  За выбранный период операций нет.");
        }

        main.Row(row).Height = 8;
        Note(main, ++row, 7, "  Выручка = оплаты − возвраты. Средний чек = оплаты / число платежей. Расходы клуба не учитываются.");
        Note(main, ++row, 7, "  Оплата и возврат относятся к исходной зоне и дате операции. Бесплатная пересадка меняет только загрузку.");
        Note(main, ++row, 7, "  Среднее по дням недели включает дни без продаж и прошедшую часть сегодняшнего дня. Прочерк — нет данных.");

        var zones = Sheet("Зоны", 21, 11, 16, 15, 14, 11, 17, 17, 17, 17);
        Header(zones, 4, "Зона", "Мест", "Начато игр", "Часы игры", "Загрузка", "Чеки", "Оплаты, ₽", "Возвраты, ₽", "Выручка, ₽", "₽ на место");
        row = 5;

        foreach (var zoneLoad in report.Load)
        {
            Row(zones, row++, zoneLoad.Zone, zoneLoad.Places, zoneLoad.Sessions, zoneLoad.Hours, zoneLoad.Percent / 100, zoneLoad.Checks, zoneLoad.Paid, zoneLoad.Returned, zoneLoad.Net, zoneLoad.PerSeat);
        }

        Table(zones, row, 10, 7, 10, 2, 3, 4, 6, 7, 8, 9);

        if (row > 5)
        {
            zones.Range(5, 4, row - 1, 4).Style.NumberFormat.Format = Number;
            zones.Range(5, 5, row - 1, 5).Style.NumberFormat.Format = "0.0%";
            Bars(zones, 5, row - 1, 9);
        }

        var week = Sheet("Дни недели", 21, 11, 14, 15, 12, 17, 17, 18, 19);
        Header(week, 4, "День недели", "Дней", "Начато игр", "Часы игры", "Чеки", "Оплаты, ₽", "Возвраты, ₽", "Выручка, ₽", "В среднем, ₽");
        row = 5;

        foreach (var weekRow in report.Week)
        {
            Row(week, row++, weekRow.Name, weekRow.Days, weekRow.Sessions, weekRow.Hours, weekRow.Checks, weekRow.Paid, weekRow.Returned, weekRow.Net, weekRow.Average);
        }

        if (row > 5)
        {
            week.Range(5, 4, row - 1, 4).Style.NumberFormat.Format = Number;
        }

        Table(week, row, 9, 6, 9, 2, 3, 4, 5, 6, 7, 8);
        Bars(week, 5, row - 1, 8);

        var dates = Sheet("По датам", 17, 21, 15, 15, 12, 18, 18, 18);
        Header(dates, 4, "Дата", "День недели", "Начато игр", "Часы игры", "Чеки", "Оплаты, ₽", "Возвраты, ₽", "Выручка, ₽");
        row = 5;

        foreach (var dayRow in report.Days)
        {
            Row(dates, row++, dayRow.Date, dayRow.Weekday, dayRow.Sessions, dayRow.Hours, dayRow.Checks, dayRow.Paid, dayRow.Returned, dayRow.Net);
        }

        if (row > 5)
        {
            dates.Range(5, 4, row - 1, 4).Style.NumberFormat.Format = Number;
        }

        Table(dates, row, 8, 6, 8, 3, 4, 5, 6, 7, 8);

        if (row > 5)
        {
            dates.Range(5, 1, row - 1, 1).Style.DateFormat.Format = "dd.mm.yyyy";
            Bars(dates, 5, row - 1, 8);
        }

        var ops = Sheet("Операции", 23, 31, 15, 12, 17, 20, 24, 36);
        Header(ops, 4, "Дата и время", "Операция", "Способ", "Чек №", "Сумма, ₽", "Зона оплаты", "Сеансы №", "Исходные места");
        row = 5;

        foreach (var operation in report.Money)
        {
            Row(ops, row, operation.Time, operation.Operation, operation.Method, operation.Payment, operation.Amount, operation.Zone, operation.Sessions, operation.Places);
            ops.Cell(row, 1).Style.DateFormat.Format = "dd.mm.yyyy hh:mm";
            ops.Range(row, 7, row, 8).Style.Alignment.WrapText = true;
            ops.Row(row).Height = 22 * (1 + Math.Max(operation.Places.Length / 28, operation.Sessions.Length / 18));
            row++;
        }

        Table(ops, row, 8, 5, 5, 5);
        book.SaveAs(path, new SaveOptions { EvaluateFormulasBeforeSaving = true });
    }

    static void Note(IXLWorksheet worksheet, int row, int columns, string text)
    {
        var line = worksheet.Range(row, 1, row, columns).Merge();
        line.Style.Fill.BackgroundColor = Pale;
        line.Style.Font.FontColor = Ink;
        line.Style.Font.FontSize = 10;
        worksheet.Cell(row, 1).Value = text;
        worksheet.Row(row).Height = 21;
    }

    static void Section(IXLWorksheet worksheet, int row, string title)
    {
        worksheet.Row(row - 1).Height = 8;
        var band = worksheet.Range(row, 1, row, 7).Merge();
        band.Style.Border.LeftBorder = XLBorderStyleValues.Thick;
        band.Style.Border.LeftBorderColor = Accent;
        band.Style.Font.Bold = true;
        band.Style.Font.FontSize = 12;
        worksheet.Cell(row, 1).Value = "   " + title;
        worksheet.Row(row).Height = 25;
    }

    static void Grid(IXLRange range, XLColor color)
    {
        var border = range.Style.Border;
        border.InsideBorder = XLBorderStyleValues.Thin;
        border.InsideBorderColor = color;
        border.OutsideBorder = XLBorderStyleValues.Thin;
        border.OutsideBorderColor = color;
    }

    static void Header(IXLWorksheet worksheet, int row, params string[] labels)
    {
        for (int columnIndex = 0; columnIndex < labels.Length; columnIndex++)
        {
            worksheet.Cell(row, columnIndex + 1).Value = labels[columnIndex];
        }

        var header = worksheet.Range(row, 1, row, labels.Length);
        header.Style.Fill.BackgroundColor = HeaderGray;
        header.Style.Font.FontColor = XLColor.White;
        header.Style.Font.Bold = true;
        header.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        header.Style.Alignment.WrapText = true;
        Grid(header, XLColor.FromHtml("#616165"));
        worksheet.Row(row).Height = 30;
    }

    static void Row(IXLWorksheet worksheet, int row, params XLCellValue[] values)
    {
        for (int columnIndex = 0; columnIndex < values.Length; columnIndex++)
        {
            var cell = worksheet.Cell(row, columnIndex + 1);

            if (values[columnIndex].IsBlank)
            {
                cell.Value = "—";
            }
            else
            {
                cell.Value = values[columnIndex];
            }

            if (values[columnIndex].IsNumber)
            {
                cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
            }
            else if (values[columnIndex].IsText)
            {
                cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
            }
            else
            {
                cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            }

            if (values[columnIndex].IsNumber || values[columnIndex].IsText)
            {
                cell.Style.Alignment.Indent = 1;
            }
        }

        var range = worksheet.Range(row, 1, row, values.Length);

        if (row % 2 == 0)
        {
            range.Style.Fill.BackgroundColor = XLColor.FromHtml("#F6F6F7");
        }
        else
        {
            range.Style.Fill.BackgroundColor = XLColor.White;
        }

        Grid(range, Line);
        worksheet.Row(row).Height = 22;
    }

    // Итог вне диапазона фильтра. SUBTOTAL(109) учитывает только видимые строки.
    static void Table(IXLWorksheet worksheet, int next, int columns, int firstMoney, int lastMoney, params int[] sums)
    {
        if (next == 5)
        {
            Note(worksheet, 5, columns, "  За выбранный период нет данных.");
            return;
        }

        worksheet.Range(4, 1, next - 1, columns).SetAutoFilter();
        worksheet.Range(5, firstMoney, next - 1, lastMoney).Style.NumberFormat.Format = Number;
        var total = worksheet.Range(next, 1, next, columns);
        total.Style.Fill.BackgroundColor = XLColor.FromHtml("#E7E7E9");
        total.Style.Font.Bold = true;
        Grid(total, Line);
        total.Style.Border.TopBorder = XLBorderStyleValues.Medium;
        total.Style.Border.TopBorderColor = Ink;
        worksheet.Row(next).Height = 25;
        worksheet.Cell(next, 1).Value = "   Итого";

        foreach (var col in sums)
        {
            var cell = worksheet.Cell(next, col);
            var letter = cell.Address.ColumnLetter;
            cell.FormulaA1 = $"SUBTOTAL(109,{letter}5:{letter}{next - 1})";
            cell.Style.NumberFormat.Format = worksheet.Cell(5, col).Style.NumberFormat.Format;
            cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
            cell.Style.Alignment.Indent = 1;
        }
    }

    static void Bars(IXLWorksheet worksheet, int start, int last, int col)
    {
        if (start > last)
        {
            return;
        }

        worksheet.Range(start, col, last, col).AddConditionalFormat()
                    .DataBar(XLColor.FromHtml("#F39298")).LowestValue().HighestValue();
    }
}
