using System;
using System.Collections.Generic;
using System.Linq;
using LitoPDF.Drawing;
using LitoPDF.Infrastructure;

namespace LitoPDF.Elements.Table
{
    internal enum TablePart
    {
        Body,
        Header,
        Footer
    }

    internal class Table : Element, IStateResettable, IContentDirectionAware
    {
        public ContentDirection ContentDirection { get; set; }
        
        public List<TableColumnDefinition> Columns { get; set; } = new();
        public List<TableCell> Cells { get; set; } = new();
        public List<TableCell> AllCells { get; set; } = new();

        // shared by the header, content and footer tables, so all three use the same column widths
        public TableColumnWidthCache ColumnWidthCache { get; set; } = new();

        public bool ExtendLastCellsToTableBottom { get; set; }

        /// <summary>
        /// The table takes all the height it is given on every page (the rest of the page) and its last cells are
        /// extended to its bottom; content after the table starts on the next page.
        /// </summary>
        public bool ExtendLastCellsToPageBottom { get; set; }
        
        private bool CacheInitialized { get; set; }
        private int StartingRowsCount { get; set; }
        private int RowsCount { get; set; }
        private int CurrentRow { get; set; }
        
        // cache that stores all cells
        // first index: row number
        // inner table: list of all cells that ends at the corresponding row
        // Built by ResetState (Initialize), which the document generator calls before the first measure.
        private TableCell[][] CellsCache { get; set; } = null!;
        private int MaxRow { get; set; }
        private int MaxRowSpan { get; set; }
        
        internal override IEnumerable<Element?> GetChildren()
        {
            return Cells;
        }

        public void ResetState()
        {
            Initialize();
            
            foreach (var x in Cells)
                x.IsRendered = false;
            
            CurrentRow = 1;
        }
        
        private void Initialize()
        {
            if (CacheInitialized)
                return;

            StartingRowsCount = Cells.Select(x => x.Row).DefaultIfEmpty(0).Max();
            RowsCount = Cells.Select(x => x.Row + x.RowSpan - 1).DefaultIfEmpty(0).Max();
            Cells = Cells.OrderBy(x => x.Row).ThenBy(x => x.Column).ToList();
            BuildCache();

            CacheInitialized = true;
        }

        private void BuildCache()
        {
            if (CellsCache != null)
                return;

            if (Cells.Count == 0)
            {
                MaxRow = 0;
                MaxRowSpan = 1;
                CellsCache = Array.Empty<TableCell[]>();
                
                return;
            }
            
            var groups = Cells
                .GroupBy(x => x.Row + x.RowSpan - 1)
                .ToDictionary(x => x.Key, x => x.OrderBy(x => x.Column).ToArray());

            MaxRow = groups.Max(x => x.Key);
            MaxRowSpan = Cells.Max(x => x.RowSpan);

            CellsCache = Enumerable
                .Range(0, MaxRow + 1)
                .Select(x => groups.TryGetValue(x, out var value) ? value : Array.Empty<TableCell>())
                .ToArray();
        }
        
        internal override SpacePlan Measure(Size availableSpace)
        {
            if (Cells.Count == 0)
                return SpacePlan.FullRender(Size.Zero);
            
            UpdateColumnsWidth(availableSpace.Width);
            var renderingCommands = PlanLayout(availableSpace);

            if (renderingCommands.Count == 0)
                return SpacePlan.Wrap();

            // summed in double, as Enumerable.Sum does, so the width is the same to the last bit
            var widthSum = 0d;
            foreach (var column in Columns)
                widthSum += column.Width;

            var width = (float)widthSum;

            var height = float.MinValue;
            foreach (var command in renderingCommands)
                height = Math.Max(height, command.Offset.Y + command.Size.Height);

            var tableSize = new Size(width, height);

            if (tableSize.Width > availableSpace.Width + Size.Epsilon)
                return SpacePlan.Wrap();

            return FindLastRenderedRow(renderingCommands) == StartingRowsCount 
                ? SpacePlan.FullRender(tableSize) 
                : SpacePlan.PartialRender(tableSize);
        }

        internal override void Draw(Size availableSpace)
        {
            UpdateColumnsWidth(availableSpace.Width);
            var renderingCommands = PlanLayout(availableSpace);

            // tagged PDF: THead, TBody or TFoot of the enclosing Table element, rows TR and cells TH or TD
            var structure = Pdf.PdfDocumentCanvas.StructureOf(Canvas);
            var partOpened = structure != null && renderingCommands.Count > 0 && structure.Begin(this, PartType);

            // drawing order: by the cells' z-index (unique in a table), which is usually the planned order already; a
            // z-index the content of a cell sets (ZIndex) comes first. Rows and cells of a tagged table are sorted by their
            // position when the structure is written, so the reading order does not follow the paint order.
            if (PageContext is { UsesZIndex: true })
                SortByContentZIndex(renderingCommands);
            else
                SortByZIndex(renderingCommands);

            foreach (var command in renderingCommands)
            {
                if (command.Measurement.Type == SpacePlanType.FullRender)
                    command.Cell.IsRendered = true;

                if (command.Measurement.Type == SpacePlanType.Wrap)
                    continue;
                
                var offset = ContentDirection == ContentDirection.LeftToRight
                    ? command.Offset
                    : new Position(availableSpace.Width - command.Offset.X - command.Size.Width, command.Offset.Y);

                var cellOpened = partOpened && BeginCell(structure!, command.Cell);

                Canvas.Translate(offset);
                command.Cell.Draw(command.Size);
                Canvas.Translate(offset.Reverse());

                if (cellOpened)
                {
                    structure!.End();
                    structure.End();
                }
            }

            if (partOpened)
                structure!.End();

            var lastRenderedRow = FindLastRenderedRow(renderingCommands);
            CurrentRow = lastRenderedRow + 1;
            
            var isFullRender = lastRenderedRow == StartingRowsCount;
            
            if (isFullRender)
                ResetState();
        }

        /// <summary>Which part of the table this is: the header rows, the body or the footer rows.</summary>
        public TablePart Part { get; set; }

        private Pdf.Tagging.StructureType PartType => Part switch
        {
            TablePart.Header => Pdf.Tagging.StructureType.THead,
            TablePart.Footer => Pdf.Tagging.StructureType.TFoot,
            _ => Pdf.Tagging.StructureType.TBody
        };

        // keys of the TR structure elements by row number (tagged PDF only)
        private object[]? RowKeys { get; set; }

        /// <summary>Opens the row (TR) and the cell (TH with a column scope in the header, otherwise TD) scopes of a cell.</summary>
        private bool BeginCell(Pdf.Tagging.StructureTree structure, TableCell cell)
        {
            if (RowKeys == null || RowKeys.Length <= cell.Row)
            {
                var keys = new object[Math.Max(cell.Row + 1, RowsCount + 1)];
                RowKeys?.CopyTo(keys, 0);
                for (var i = RowKeys?.Length ?? 0; i < keys.Length; i++)
                    keys[i] = new object();
                RowKeys = keys;
            }

            if (!structure.Begin(RowKeys[cell.Row], Pdf.Tagging.StructureType.TR, order: cell.Row))
                return false;

            var header = Part == TablePart.Header;

            structure.Begin(cell, header ? Pdf.Tagging.StructureType.TH : Pdf.Tagging.StructureType.TD, order: cell.Column,
                scope: header ? Pdf.Tagging.HeaderScope.Column : Pdf.Tagging.HeaderScope.None,
                rowSpan: cell.RowSpan, columnSpan: cell.ColumnSpan);

            structure.Ensure();

            return true;
        }

        private static void SortByContentZIndex(List<TableCellRenderingCommand> commands)
        {
            // stable sort by the z-index of the cell's content, then by the cell's own (planning) z-index
            var keyed = new List<(int Content, int Cell, TableCellRenderingCommand Command)>(commands.Count);
            foreach (var command in commands)
                keyed.Add((ZIndexOrder.Of(command.Cell), command.Cell.ZIndex, command));

            keyed.Sort(static (x, y) => x.Content != y.Content ? x.Content.CompareTo(y.Content) : x.Cell.CompareTo(y.Cell));

            for (var i = 0; i < keyed.Count; i++)
                commands[i] = keyed[i].Command;
        }

        private static void SortByZIndex(List<TableCellRenderingCommand> commands)
        {
            for (var i = 1; i < commands.Count; i++)
            {
                if (commands[i - 1].Cell.ZIndex > commands[i].Cell.ZIndex)
                {
                    commands.Sort(static (x, y) => x.Cell.ZIndex.CompareTo(y.Cell.ZIndex));
                    return;
                }
            }
        }

        /// <summary>
        /// The last row whose every planned cell is drawn completely (now or on an earlier page) and above which no cell
        /// is still unfinished; 0 when there is none. A cell spanning several rows that continues on the next page keeps
        /// its first row unfinished, so the next page starts there: the rows below it that are done are skipped (their
        /// cells are rendered), and the spanning cell continues at the top of the next page beside the rows that follow.
        /// </summary>
        private int FindLastRenderedRow(List<TableCellRenderingCommand> commands)
        {
            // the first row of a cell that is not finished on this page: no row from it on is done
            var firstUnfinishedRow = int.MaxValue;

            foreach (var command in commands)
            {
                if (!IsDone(command))
                    firstUnfinishedRow = Math.Min(firstUnfinishedRow, command.Cell.Row);
            }

            var lastRow = 0;

            foreach (var command in commands)
            {
                var row = command.Cell.Row;

                if (row <= lastRow || row >= firstUnfinishedRow || !IsDone(command))
                    continue;

                // every command of this row must be done
                var rowIsDone = true;
                foreach (var other in commands)
                {
                    if (other.Cell.Row == row && !IsDone(other))
                    {
                        rowIsDone = false;
                        break;
                    }
                }

                if (rowIsDone)
                    lastRow = row;
            }

            // rows after it whose cells were all drawn on an earlier page beside a spanning cell that continued: done too
            // (only a table with cells spanning rows can have them)
            if (MaxRowSpan > 1)
            {
                while (lastRow < StartingRowsCount && lastRow + 1 < firstUnfinishedRow && RowIsDone(lastRow + 1, commands))
                    lastRow++;
            }

            return lastRow;

            static bool IsDone(TableCellRenderingCommand command) =>
                command.Cell.IsRendered || command.Measurement.Type == SpacePlanType.FullRender;
        }

        // cells by their first row, built for tables with cells spanning rows (for the others CellsCache is the same)
        private TableCell[][]? CellsByFirstRow { get; set; }

        /// <summary>Whether every cell that starts in the row is drawn completely, now or on an earlier page.</summary>
        private bool RowIsDone(int row, List<TableCellRenderingCommand> commands)
        {
            CellsByFirstRow ??= BuildCellsByFirstRow();

            if (row >= CellsByFirstRow.Length)
                return true;

            foreach (var cell in CellsByFirstRow[row])
            {
                if (cell.IsRendered)
                    continue;

                var drawnNow = false;
                foreach (var command in commands)
                {
                    if (command.Cell == cell && command.Measurement.Type == SpacePlanType.FullRender)
                    {
                        drawnNow = true;
                        break;
                    }
                }

                if (!drawnNow)
                    return false;
            }

            return true;

            TableCell[][] BuildCellsByFirstRow()
            {
                var groups = Cells.GroupBy(x => x.Row).ToDictionary(x => x.Key, x => x.ToArray());

                return Enumerable
                    .Range(0, StartingRowsCount + 1)
                    .Select(x => groups.TryGetValue(x, out var value) ? value : Array.Empty<TableCell>())
                    .ToArray();
            }
        }
        
        private void UpdateColumnsWidth(float availableWidth)
        {
            // fixed columns are cheap to compute and depend only on the available width
            if (!Columns.Any(x => x.AllowShrink || x.AllowGrow))
            {
                SetRelativeAndConstantWidths(availableWidth);
                return;
            }

            // auto-sized columns measure every cell, so cache the result per available width;
            // the table may be measured at several widths (e.g. inside ScaleToFit or Row.AutoItem)
            if (!ColumnWidthCache.TryGetValue(availableWidth, out var widths))
            {
                widths = CalculateAutoSizedWidths(availableWidth);
                ColumnWidthCache[availableWidth] = widths;
            }

            for (var i = 0; i < Columns.Count; i++)
                Columns[i].Width = widths[i];
        }

        private void SetRelativeAndConstantWidths(float availableWidth)
        {
            var constantWidth = Columns.Sum(x => x.ConstantSize);
            var relativeWidth = Columns.Sum(x => x.RelativeSize);

            var widthPerRelativeUnit = (relativeWidth > 0) ? (availableWidth - constantWidth) / relativeWidth : 0;

            foreach (var column in Columns)
                column.Width = column.ConstantSize + column.RelativeSize * widthPerRelativeUnit;
        }

        private float[] CalculateAutoSizedWidths(float availableWidth)
        {
            SetRelativeAndConstantWidths(availableWidth);

            var singleCells = AllCells.Where(c => c is { ColumnSpan: 1, RowSpan: 1 }).ToList();
            var naturalWidths = new Dictionary<int, float>();

            // the widest single-column cell in the column; a column with no such cells keeps its width
            float GetNaturalWidth(int index)
            {
                if (naturalWidths.TryGetValue(index, out var cached))
                    return cached;

                var cellsInColumn = singleCells.Where(c => c.Column == index + 1).ToList();

                var width = cellsInColumn.Any()
                    ? cellsInColumn.Max(c => c.Measure(Size.Max).Width)
                    : Columns[index].Width;

                naturalWidths[index] = width;
                return width;
            }

            for (var index = 0; index < Columns.Count; index++)
            {
                var column = Columns[index];

                if (column.AllowShrink)
                    column.Width = Math.Min(column.Width, GetNaturalWidth(index));
            }

            var growingColumns = Enumerable
                .Range(0, Columns.Count)
                .Where(index => Columns[index].AllowGrow)
                .ToList();

            var remainingWidth = availableWidth - Columns.Sum(c => c.Width);

            while (remainingWidth > Size.Epsilon && growingColumns.Any())
            {
                var growStep = remainingWidth / growingColumns.Count;
                var anyColumnHasGrown = false;

                foreach (var index in growingColumns)
                {
                    var column = Columns[index];
                    var newWidth = Math.Min(column.Width + growStep, Math.Max(column.Width, GetNaturalWidth(index)));

                    if (newWidth > column.Width + Size.Epsilon)
                        anyColumnHasGrown = true;

                    column.Width = newWidth;
                    remainingWidth = availableWidth - Columns.Sum(c => c.Width);

                    if (remainingWidth <= Size.Epsilon)
                        break;
                }

                if (!anyColumnHasGrown)
                    break;
            }

            if (remainingWidth > 0)
                Columns.Last().Width += remainingWidth;

            return Columns.Select(x => x.Width).ToArray();
        }
        // Reused by every PlanLayout of this table: a plan is used before the next one is made (Measure, then
        // Draw), and a table never plans itself again while it measures or draws its cells. The command objects are
        // recycled too; nobody keeps them after the plan is used.
        private readonly List<TableCellRenderingCommand> _plan = [];
        private readonly List<TableCellRenderingCommand> _commandPool = [];
        private readonly Dictionary<int, float> _rowBottomOffsets = [];
        private float[] _columnOffsets = [];

        private TableCellRenderingCommand RentCommand(int index)
        {
            if (index < _commandPool.Count)
                return _commandPool[index];

            var command = new TableCellRenderingCommand { Cell = null! };
            _commandPool.Add(command);
            return command;
        }

        private List<TableCellRenderingCommand> PlanLayout(Size availableSpace)
        {
            var columnOffsets = GetColumnLeftOffsets(Columns);
            
            var commands = GetRenderingCommands();

            if (commands.Count == 0)
                return commands;

            if (ExtendLastCellsToTableBottom || ExtendLastCellsToPageBottom)
            {
                var tableHeight = float.MinValue;
                foreach (var command in commands)
                    tableHeight = Math.Max(tableHeight, command.Offset.Y + command.Size.Height);

                // the space of the page; not the unbounded space of a measurement (an auto-sized row item, Unconstrained)
                if (ExtendLastCellsToPageBottom && availableSpace.Height < Size.Infinity - Size.Epsilon)
                    tableHeight = Math.Max(tableHeight, availableSpace.Height);

                AdjustLastCellSizes(tableHeight, commands);
            }

            return commands;

            float[] GetColumnLeftOffsets(List<TableColumnDefinition> columns)
            {
                if (_columnOffsets.Length != columns.Count + 1)
                    _columnOffsets = new float[columns.Count + 1];

                var cellOffsets = _columnOffsets;
                cellOffsets[0] = 0;

                for (var column = 1; column < cellOffsets.Length; column++)
                    cellOffsets[column] = columns[column - 1].Width + cellOffsets[column - 1];

                return cellOffsets;
            }

            float RowBottom(int row) => _rowBottomOffsets.TryGetValue(row, out var offset) ? offset : 0;
            
            List<TableCellRenderingCommand> GetRenderingCommands()
            {
                var rowBottomOffsets = _rowBottomOffsets;
                rowBottomOffsets.Clear();

                var commands = _plan;
                commands.Clear();
                var pooled = 0;
                
                var currentRow = CurrentRow;
                var maxRenderingRow = RowsCount;
                var stopped = false;

                for (var cacheRow = CurrentRow; cacheRow <= MaxRow && !stopped; cacheRow++)
                foreach (var cell in CellsCache[cacheRow])
                {
                    // a cell spanning several rows whose content was fully drawn on an earlier page
                    // is still listed under its bottom row; drawing it again would repeat its content
                    if (cell.IsRendered)
                        continue;

                    // update position of previous row
                    if (cell.Row > currentRow)
                    {
                        rowBottomOffsets[currentRow] = Math.Max(RowBottom(currentRow), RowBottom(currentRow - 1));
                            
                        if (RowBottom(currentRow - 1) > availableSpace.Height + Size.Epsilon)
                        {
                            stopped = true;
                            break;
                        }

                        for (var row = cell.Row; row < cell.Row + (cell.Row - currentRow); row++)
                            rowBottomOffsets[row] = Math.Max(RowBottom(row - 1), RowBottom(row));
                        
                        currentRow = cell.Row;
                    }
                    
                    // cell visibility optimizations
                    if (cell.Row > maxRenderingRow + MaxRowSpan)
                    {
                        stopped = true;
                        break;
                    }

                    // calculate cell position / size
                    var topOffset = RowBottom(cell.Row - 1);
                    
                    var availableWidth = GetCellWidth(cell);
                    var availableHeight = availableSpace.Height - topOffset;
                    var availableCellSize = new Size(availableWidth, availableHeight);

                    var cellSize = cell.Measure(availableCellSize);

                    // corner case: if cell within the row is not fully rendered, do not attempt to render next row
                    if (cellSize.Type == SpacePlanType.PartialRender)
                    {
                        maxRenderingRow = Math.Min(maxRenderingRow, cell.Row + cell.RowSpan - 1);
                    }

                    // corner case: if cell within the row want to wrap to the next page, do not attempt to render this row
                    if (cellSize.Type == SpacePlanType.Wrap)
                    {
                        maxRenderingRow = Math.Min(maxRenderingRow, cell.Row - 1);
                        continue;
                    }

                    // update position of the last row that cell occupies
                    var bottomRow = cell.Row + cell.RowSpan - 1;
                    rowBottomOffsets[bottomRow] = Math.Max(RowBottom(bottomRow), topOffset + cellSize.Height);

                    // accept cell to be rendered
                    var command = RentCommand(pooled++);
                    command.Cell = cell;
                    command.Measurement = cellSize;
                    command.Size = new Size(availableWidth, cellSize.Height);
                    command.Offset = new Position(columnOffsets[cell.Column - 1], topOffset);
                    commands.Add(command);
                }

                if (commands.Count == 0)
                    return commands;

                var maxRow = int.MinValue;
                foreach (var command in commands)
                    maxRow = Math.Max(maxRow, command.Cell.Row + command.Cell.RowSpan);

                for (var row = CurrentRow; row < maxRow; row++)
                    rowBottomOffsets[row] = Math.Max(RowBottom(row - 1), RowBottom(row));

                AdjustCellSizes(commands);
                
                // corner case: reject cell if other cells within the same row are rejected (in place, order kept)
                var kept = 0;
                for (var i = 0; i < commands.Count; i++)
                {
                    if (commands[i].Cell.Row <= maxRenderingRow)
                        commands[kept++] = commands[i];
                }

                commands.RemoveRange(kept, commands.Count - kept);
                return commands;
            }
            
            // corner sase: if two cells end up on the same row (a.Row + a.RowSpan = b.Row + b.RowSpan),
            // bottom edges of their bounding boxes should be at the same level
            void AdjustCellSizes(List<TableCellRenderingCommand> commands)
            {
                foreach (var command in commands)
                {
                    var lastRow = command.Cell.Row + command.Cell.RowSpan - 1;
                    var height = RowBottom(lastRow) - command.Offset.Y;
                    
                    command.Size = new Size(command.Size.Width, height);
                    command.Offset = new Position(command.Offset.X, RowBottom(command.Cell.Row - 1));
                }
            }

            // corner sase: all cells, that are last ones in their respective columns, should take all remaining space
            static void AdjustLastCellSizes(float tableHeight, List<TableCellRenderingCommand> commands)
            {
                var columnsCount = int.MinValue;
                foreach (var command in commands)
                    columnsCount = Math.Max(columnsCount, command.Cell.Column + command.Cell.ColumnSpan - 1);
                
                for (var column = 1; column <= columnsCount; column++)
                {
                    // the first of the cells in the column that end lowest
                    TableCellRenderingCommand? lastCellInColumn = null;

                    foreach (var command in commands)
                    {
                        if (command.Cell.Column <= column && column < command.Cell.Column + command.Cell.ColumnSpan
                            && (lastCellInColumn == null || command.Cell.Row + command.Cell.RowSpan > lastCellInColumn.Cell.Row + lastCellInColumn.Cell.RowSpan))
                        {
                            lastCellInColumn = command;
                        }
                    }
                
                    if (lastCellInColumn == null)
                        continue;
                
                    lastCellInColumn.Size = new Size(lastCellInColumn.Size.Width, tableHeight - lastCellInColumn.Offset.Y);
                }
            }

            float GetCellWidth(TableCell cell)
            {
                return columnOffsets[cell.Column + cell.ColumnSpan - 1] - columnOffsets[cell.Column - 1];
            }
        }
    }
}