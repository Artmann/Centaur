using System.Text;
using Centaur.Core.Terminal;

namespace Centaur.Rendering;

public readonly record struct TextSelection(
    int StartColumn,
    int StartRow,
    int EndColumn,
    int EndRow
)
{
    public static TextSelection Normalize(
        int anchorCol,
        int anchorRow,
        int currentCol,
        int currentRow
    )
    {
        if (anchorRow > currentRow || (anchorRow == currentRow && anchorCol > currentCol))
        {
            return new TextSelection(currentCol, currentRow, anchorCol, anchorRow);
        }
        return new TextSelection(anchorCol, anchorRow, currentCol, currentRow);
    }

    public static bool IsInSelection(int x, int y, TextSelection sel)
    {
        if (y < sel.StartRow || y > sel.EndRow)
        {
            return false;
        }
        if (sel.StartRow == sel.EndRow)
        {
            return x >= sel.StartColumn && x < sel.EndColumn;
        }
        if (y == sel.StartRow)
        {
            return x >= sel.StartColumn;
        }
        if (y == sel.EndRow)
        {
            return x < sel.EndColumn;
        }
        return true;
    }

    static bool IsWordChar(int codepoint) =>
        codepoint == '_' || (Rune.TryCreate(codepoint, out var rune) && Rune.IsLetterOrDigit(rune));

    /// <summary>Whether the cell at a column is part of a word. The second column of a wide
    /// character answers for the character, so CJK text selects as one run.</summary>
    static bool IsWordCell(ScreenBuffer buffer, int col, int row)
    {
        var codepoint = buffer[col, row].codepoint;
        if (codepoint == Cell.WideSpacer && col > 0)
        {
            codepoint = buffer[col - 1, row].codepoint;
        }
        return IsWordChar(codepoint);
    }

    public static int FindWordStart(ScreenBuffer buffer, int col, int row)
    {
        bool wordChar = IsWordCell(buffer, col, row);
        while (col > 0 && IsWordCell(buffer, col - 1, row) == wordChar)
        {
            col--;
        }
        return col;
    }

    public static int FindWordEnd(ScreenBuffer buffer, int col, int row)
    {
        bool wordChar = IsWordCell(buffer, col, row);
        while (col < buffer.columns - 1 && IsWordCell(buffer, col + 1, row) == wordChar)
        {
            col++;
        }
        return col + 1;
    }

    public static string ExtractText(ScreenBuffer buffer, TextSelection sel)
    {
        var sb = new StringBuilder();
        for (int y = sel.StartRow; y <= sel.EndRow; y++)
        {
            int startX = (y == sel.StartRow) ? sel.StartColumn : 0;
            int endX = (y == sel.EndRow) ? sel.EndColumn : buffer.columns;

            for (int x = startX; x < endX; x++)
            {
                AppendCell(sb, buffer[x, y]);
            }

            if (y < sel.EndRow)
            {
                TrimTrailingSpaces(sb);
                sb.Append('\n');
            }
        }

        TrimTrailingSpaces(sb);
        return sb.ToString();
    }

    /// <summary>Appends a cell's character, skipping the second column of a wide character so
    /// it is copied once.</summary>
    static void AppendCell(StringBuilder sb, Cell cell)
    {
        if (cell.codepoint != Cell.WideSpacer)
        {
            sb.Append(char.ConvertFromUtf32(cell.codepoint));
        }
    }

    static void TrimTrailingSpaces(StringBuilder sb)
    {
        while (sb.Length > 0 && sb[sb.Length - 1] == ' ')
        {
            sb.Length--;
        }
    }
}
