namespace FamilyScreensaver.Core.Layouts;

/// <summary>
/// A cell's position and size, in the same units as the screen size passed in. Portrait cells are two
/// rows tall.
/// </summary>
public readonly record struct CellRect(double X, double Y, double Width, double Height, bool IsPortrait = false);

/// <summary>
/// Lays out the mosaic: a set number of rows, split into columns of 3:2 landscape cells, where some
/// columns have a portrait cell two rows tall (about 3:4). Every cell is the same width, so the pattern
/// shifts from column to column without leaving holes.
/// </summary>
public static class MosaicGrid
{
    /// <summary>Landscape cells are about 3:2; a portrait cell (two rows) is then about 3:4.</summary>
    public const double CellAspect = 1.5;

    public static (int Rows, int Columns) Dimensions(double width, double height, int rows)
    {
        if (width <= 0 || height <= 0)
            return (1, 1);
        rows = Math.Max(1, rows);
        int columns = Math.Max(1, (int)Math.Round(width / (height / rows * CellAspect)));
        return (rows, columns);
    }

    /// <summary>
    /// Cells column by column, with <paramref name="gap"/> between cells and around the edge. With two or
    /// more rows, every other column (starting at a random one) gets a portrait cell at a random height;
    /// with five or more rows those columns may get two. There is always a landscape cell (the clock needs one).
    /// </summary>
    public static IReadOnlyList<CellRect> Cells(double width, double height, double gap, int rows, Random? random = null)
    {
        random ??= new Random();
        (rows, int columns) = Dimensions(width, height, rows);
        double cellWidth = Math.Max(1, (width - gap * (columns + 1)) / columns);
        double rowHeight = Math.Max(1, (height - gap * (rows + 1)) / rows);

        var cells = new List<CellRect>();
        int parity = random.Next(2);
        int previousStart = -1;
        for (int c = 0; c < columns; c++)
        {
            double x = gap + c * (cellWidth + gap);
            bool[] portraitStarts = new bool[rows];
            if (rows >= 2 && c % 2 == parity && !(rows == 2 && columns == 1))
            {
                int portraits = rows >= 5 && random.Next(2) == 0 ? 2 : 1;
                PlacePortraits(portraitStarts, portraits, previousStart, random);
                previousStart = Array.IndexOf(portraitStarts, true);
            }

            for (int r = 0; r < rows; r++)
            {
                double y = gap + r * (rowHeight + gap);
                if (portraitStarts[r])
                {
                    cells.Add(new CellRect(x, y, cellWidth, rowHeight * 2 + gap, IsPortrait: true));
                    r++; // it covers the next row too
                }
                else
                {
                    cells.Add(new CellRect(x, y, cellWidth, rowHeight));
                }
            }
        }
        return cells;
    }

    /// <summary>Marks where portrait cells start, so they don't overlap; avoids repeating the last column's spot.</summary>
    private static void PlacePortraits(bool[] starts, int count, int avoid, Random random)
    {
        int rows = starts.Length;
        for (int placed = 0, attempts = 0; placed < count && attempts < 50; attempts++)
        {
            int r = random.Next(rows - 1); // a portrait needs this row and the next
            bool free = !starts[r] && !(r > 0 && starts[r - 1]) && !(r + 1 < rows && starts[r + 1]);
            if (!free || (r == avoid && rows > 2 && attempts < 25))
                continue;
            starts[r] = true;
            placed++;
        }
    }
}
