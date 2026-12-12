using System;
using System.Collections.Generic;
using System.Linq;
using LitoPDF.Drawing.Exceptions;
using LitoPDF.Elements;
using LitoPDF.Elements.Table;
using LitoPDF.Infrastructure;

namespace LitoPDF.Fluent
{
    public class TableColumnsDefinitionDescriptor
    {
        internal List<TableColumnDefinition> Columns { get; } = new();
        
        public void ConstantColumn(float width, Unit unit = Unit.Point, bool allowShrink = false, bool allowGrow = false)
        {
            ComplexColumn(allowShrink, allowGrow, constantWidth: width.ToPoints(unit));
        }
        
        public void RelativeColumn(float width = 1, bool allowShrink = false, bool allowGrow = false)
        {
            ComplexColumn(allowShrink, allowGrow, relativeWidth: width);
        }

        private void ComplexColumn(bool allowShrink, bool allowGrow, float constantWidth = 0, float relativeWidth = 0)
        {
            var columnDefinition = new TableColumnDefinition(constantWidth, relativeWidth, allowShrink, allowGrow);
            Columns.Add(columnDefinition);
        }
    }

    public class TableCellDescriptor
    {
        private ICollection<TableCell> Cells { get; }

        internal TableCellDescriptor(ICollection<TableCell> cells)
        {
            Cells = cells;
        }
        
        public ITableCellContainer Cell()
        {
            var cell = new TableCell();
            Cells.Add(cell);
            return cell;
        }
    }
    
    public class TableDescriptor
    {
        private Table HeaderTable { get; } = new() { Part = TablePart.Header };
        private Table ContentTable { get; } = new();
        private Table FooterTable { get; } = new() { Part = TablePart.Footer };

        public void ColumnsDefinition(Action<TableColumnsDefinitionDescriptor> handler)
        {
            var descriptor = new TableColumnsDefinitionDescriptor();
            handler(descriptor);

            HeaderTable.Columns = descriptor.Columns;
            ContentTable.Columns = descriptor.Columns;
            FooterTable.Columns = descriptor.Columns;
        }
        
        /// <summary>
        /// On every page, the last cell of each column of the body is extended to the bottom of the body on that page,
        /// so a column whose last cell ends higher (beside a cell spanning more rows) has no gap under it.
        /// </summary>
        public void ExtendLastCellsToTableBottom()
        {
            ContentTable.ExtendLastCellsToTableBottom = true;
        }

        /// <summary>
        /// The body takes all the height left for it on every page it is on, and the last cell of each column is extended
        /// to its bottom: the borders and backgrounds of the last cells reach the table footer, or the end of the space the
        /// table is given (the rest of the page content area). Content after the table therefore starts on the next page.
        /// In an unbounded space (an auto-sized row item, <c>Unconstrained</c>) the body keeps its own height.
        /// </summary>
        public void ExtendLastCellsToPageBottom()
        {
            ContentTable.ExtendLastCellsToPageBottom = true;
        }
        
        public void Header(Action<TableCellDescriptor> handler)
        {
            var descriptor = new TableCellDescriptor(HeaderTable.Cells);
            handler(descriptor);
        }
        
        public void Footer(Action<TableCellDescriptor> handler)
        {
            var descriptor = new TableCellDescriptor(FooterTable.Cells);
            handler(descriptor);
        }
        
        public ITableCellContainer Cell()
        {
            var cell = new TableCell();
            ContentTable.Cells.Add(cell);
            return cell;
        }

        internal IElement CreateElement()
        {
            var container = new Container();

            List<TableCell> allTableCells = new();
            var tables = new List<Table>() { HeaderTable, ContentTable, FooterTable };
            var columnWidthCache = new TableColumnWidthCache();

            foreach (var table in tables)
                allTableCells.AddRange(table.Cells);

            foreach (var table in tables)
            {
                table.AllCells = allTableCells;
                table.ColumnWidthCache = columnWidthCache;
            }

            ConfigureTable(HeaderTable);
            ConfigureTable(ContentTable);
            ConfigureTable(FooterTable);
            
            // tagged PDF: one Table element for the whole table, however many pages it spans
            container
                .Element(new StructureElement { Type = Pdf.Tagging.StructureType.Table })
                .Decoration(decoration =>
                {
                    decoration.Before().Element(HeaderTable);
                    decoration.Content().Element(ContentTable);
                    decoration.After().Element(FooterTable);
                });

            return container;
        }

        private static void ConfigureTable(Table table)
        {
            if (!table.Columns.Any())
                throw new DocumentComposeException($"Table should have at least one column. Please call the '{nameof(ColumnsDefinition)}' method to define columns.");
            
            table.PlanCellPositions();
            table.ValidateCellPositions();
        }
    }
    
    public static class TableExtensions
    {
        public static void Table(this IContainer element, Action<TableDescriptor> handler)
        {
            var descriptor = new TableDescriptor();
            handler(descriptor);
            element.Element(descriptor.CreateElement());
        }
    }

    public static class TableCellExtensions
    {
        private static ITableCellContainer TableCell(this ITableCellContainer element, Action<TableCell> handler)
        {
            if (element is TableCell tableCell)
                handler(tableCell);
            
            return element;
        }
        
        public static ITableCellContainer Column(this ITableCellContainer tableCellContainer, uint value)
        {
            return tableCellContainer.TableCell(x => x.Column = (int)value);
        }
        
        public static ITableCellContainer ColumnSpan(this ITableCellContainer tableCellContainer, uint value)
        {
            return tableCellContainer.TableCell(x => x.ColumnSpan = (int)value);
        }
        
        public static ITableCellContainer Row(this ITableCellContainer tableCellContainer, uint value)
        {
            return tableCellContainer.TableCell(x => x.Row = (int)value);
        }
        
        public static ITableCellContainer RowSpan(this ITableCellContainer tableCellContainer, uint value)
        {
            return tableCellContainer.TableCell(x => x.RowSpan = (int)value);
        }
    }
}