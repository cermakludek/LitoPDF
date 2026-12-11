using System;
using System.Collections.Generic;
using System.Linq;
using LitoPDF.Fluent;

namespace LitoPDF.Elements.Table
{
    static class TableLayoutPlanner
    {
        public static void PlanCellPositions(this Table table)
        {
            PlanCellPositions(table.Columns.Count, table.Cells);
        }
        
        private static void PlanCellPositions(int columnsCount, ICollection<TableCell> cells)
        {
            var cellsWindow = new List<TableCell>();
            (int x, int y) currentLocation = (1, 1);
            var zIndex = 0;
            
            foreach (var cell in cells)
            {
                cell.ZIndex = zIndex;
                zIndex++;
                
                if (cellsWindow.Count > Math.Max(columnsCount, 16))
                {
                    // keep the cells reaching below the current row, in order (in place: this runs for most cells)
                    var kept = 0;
                    for (var i = 0; i < cellsWindow.Count; i++)
                    {
                        if (cellsWindow[i].Row + cellsWindow[i].RowSpan > currentLocation.y)
                            cellsWindow[kept++] = cellsWindow[i];
                    }

                    cellsWindow.RemoveRange(kept, cellsWindow.Count - kept);
                }

                SetPartialLocation(cell);

                if (cell.HasLocation())
                {
                    cellsWindow.Add(cell);
                    currentLocation = (cell.Column, cell.Row);
                    continue;
                }

                if (currentLocation.x > columnsCount)
                    throw new ArgumentException();

                // the positions from the current one on: the rest of the current row, then every following row
                var placed = false;
                for (var y = currentLocation.y; !placed && y <= currentLocation.y + 1_000_000; y++)
                {
                    for (var x = y == currentLocation.y ? currentLocation.x : 1; x <= columnsCount; x++)
                    {
                        if (x + cell.ColumnSpan - 1 > columnsCount)
                            continue;

                        cell.Column = x;
                        cell.Row = y;

                        if (cell.CollidesWithAnyOf(cellsWindow))
                            continue;

                        cellsWindow.Add(cell);
                        currentLocation = (cell.Column, cell.Row);
                        placed = true;
                        break;
                    }
                }
            }
        }

        private static bool CollidesWith(this TableCell cell, TableCell neighbour)
        {
            return cell.Column < neighbour.Column + neighbour.ColumnSpan &&
                   cell.Column + cell.ColumnSpan > neighbour.Column &&
                   cell.Row < neighbour.Row + neighbour.RowSpan &&
                   cell.RowSpan + cell.Row > neighbour.Row;
        }
        
        private static bool CollidesWithAnyOf(this TableCell cell, List<TableCell> neighbours)
        {
            foreach (var neighbour in neighbours)
            {
                if (cell.CollidesWith(neighbour))
                    return true;
            }

            return false;
        }

        private static void SetPartialLocation(this TableCell cell)
        {
            if (cell.Row == default && cell.Column == default)
                return;

            if (cell.Row == default)
                cell.Row = 1;
            
            if (cell.Column == default)
                cell.Column = 1;
        }
        
        private static bool HasLocation(this TableCell cell)
        {
            return cell.Row != 0 && cell.Column != 0;
        }
    }
}
