using System;
using Microsoft.Xna.Framework;

namespace Utopic;

internal sealed class PadKeyboard
{
    public const string Delete = "DEL", Done = "DONE", Clear = "CLEAR", Space = "SPACE", Shift = "Aa";
    private static string[] Keys(string characters) => Array.ConvertAll(characters.ToCharArray(), c => c.ToString());

    private static readonly string[][] NumberRows =
        [Keys("789"), Keys("456"), Keys("123"), [Delete, "0", Done]];
    private static readonly string[][] HexRows =
        [Keys("0123"), Keys("4567"), Keys("89AB"), Keys("CDEF"), [Clear, Delete, Done]];
    private static readonly string[][] NameRows =
        [Keys("1234567890"), Keys("QWERTYUIOP"), Keys("ASDFGHJKL-"), Keys("ZXCVBNM_.'"), [Space, Clear, Delete, Done]];
    private static readonly string[][] SeedRows =
        [Keys("1234567890"), Keys("QWERTYUIOP"), Keys("ASDFGHJKL"), Keys("ZXCVBNM-_"), [Shift, Clear, Delete, Done]];
    private static readonly string[][] AddressRows =
        [Keys("1234567890"), Keys("QWERTYUIOP"), Keys("ASDFGHJKL-"), Keys("ZXCVBNM.:"), [Shift, "[", "]", Clear, Delete, Done]];

    private readonly string[][] rows;
    private bool lowerCase;
    public int Row { get; private set; }
    public int Column { get; private set; }
    public int RowCount => rows.Length;
    public int Columns(int row) => rows[row].Length;
    public string Selected => Label(Row, Column);

    public PadKeyboard(Screen screen, int field)
    {
        rows = screen switch
        {
            Screen.BotOptions => NumberRows,
            Screen.Network when field == MainMenu.NetworkCode => HexRows,
            Screen.Network when field == MainMenu.NetworkAddress => AddressRows,
            Screen.Setup when field == MainMenu.SeedIndex => SeedRows,
            _ => NameRows
        };
        if (rows == NameRows) Row = 2; // Start on A.
    }

    public string Label(int row, int column)
    {
        string key = rows[row][column];
        return lowerCase && key.Length == 1 ? key.ToLowerInvariant() : key;
    }

    public void ToggleCase() => lowerCase = !lowerCase;

    public void Move(Point step)
    {
        int count = Columns(Row);
        if (step.Y != 0)
        {
            // Keep focus near the same horizontal position across wider action keys.
            Row = (Row + step.Y + RowCount) % RowCount;
            Column = (2 * Column + 1) * Columns(Row) / (2 * count);
        }
        else Column = (Column + step.X + count) % count;
    }
}
