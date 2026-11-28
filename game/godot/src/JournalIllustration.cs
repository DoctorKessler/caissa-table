using System;
using System.Collections.Generic;
using Godot;

namespace CaissaGame;

/// <summary>Draw an illustrative chess position; hover to animate multi-step examples.</summary>
public partial class JournalIllustration : Control
{
    public string Topic { get; set; } = "";
    private bool _hover;
    private double _elapsed;
    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Stop;
        TooltipText = "Hover to play the illustrated sequence";
        MouseEntered += () => { _hover = true; _elapsed = 0; QueueRedraw(); };
        MouseExited += () => { _hover = false; _elapsed = 0; QueueRedraw(); };
    }
    public override void _Process(double delta)
    {
        if (!_hover || (Topic != "en-passant" && Topic != "castle" && Topic != "promotion")) return;
        _elapsed += delta;
        QueueRedraw();
    }
    public override void _Draw()
    {
        var size = Math.Min(Size.X, Size.Y);
        var cell = size / 8f;
        var light = new Color("#e8dcc7"); var dark = new Color("#7a5b54");
        for (var row = 0; row < 8; row++)
            for (var col = 0; col < 8; col++)
                DrawRect(new Rect2(col * cell, row * cell, cell, cell), (row + col) % 2 == 0 ? light : dark);
        var pieces = new List<(int col, int row, string piece, bool white)>();
        if (Topic == "en-passant")
        {
            var frame = _hover ? (int)(_elapsed / 1.2) % 3 : 0;
            if (frame == 0) { pieces.Add((4, 3, "P", true)); pieces.Add((3, 1, "P", false)); }
            if (frame == 1) { pieces.Add((4, 3, "P", true)); pieces.Add((3, 3, "P", false)); }
            if (frame == 2) pieces.Add((3, 2, "P", true));
        }
        else if (Topic == "castle")
        {
            var frame = _hover ? (int)(_elapsed / 1.2) % 2 : 0;
            pieces.Add((frame == 0 ? 4 : 6, 7, "K", true));
            pieces.Add((frame == 0 ? 7 : 5, 7, "R", true));
        }
        else if (Topic == "promotion")
        {
            var frame = _hover ? (int)(_elapsed / 1.2) % 2 : 0;
            pieces.Add((4, frame == 0 ? 1 : 0, frame == 0 ? "P" : "Q", true));
        }
        else if (Topic == "fork")
        {
            pieces.Add((4, 4, "N", true)); pieces.Add((3, 2, "Q", false)); pieces.Add((5, 2, "K", false));
        }
        else if (Topic == "pin")
        {
            pieces.Add((4, 7, "R", true)); pieces.Add((4, 1, "N", false)); pieces.Add((4, 0, "K", false));
        }
        else if (Topic == "check")
        {
            pieces.Add((4, 7, "R", true)); pieces.Add((4, 0, "K", false));
        }
        else if (Topic == "checkmate")
        {
            pieces.Add((5, 2, "K", true)); pieces.Add((6, 1, "Q", true)); pieces.Add((7, 1, "R", true)); pieces.Add((7, 0, "K", false));
        }
        else
        {
            var back = new[] { "R", "N", "B", "Q", "K", "B", "N", "R" };
            for (var col = 0; col < 8; col++)
            {
                pieces.Add((col, 0, back[col], false)); pieces.Add((col, 1, "P", false));
                pieces.Add((col, 6, "P", true)); pieces.Add((col, 7, back[col], true));
            }
            void Move(int fromCol, int fromRow, int toCol, int toRow)
            {
                var index = pieces.FindIndex(piece => piece.col == fromCol && piece.row == fromRow);
                if (index < 0) return;
                var oldPiece = pieces[index];
                pieces[index] = (toCol, toRow, oldPiece.piece, oldPiece.white);
            }
            if (Topic == "sicilian") { Move(4, 6, 4, 4); Move(2, 1, 2, 3); }
            if (Topic == "italian") { Move(4, 6, 4, 4); Move(4, 1, 4, 3); Move(6, 7, 5, 5); Move(1, 0, 2, 2); Move(5, 7, 2, 4); }
            if (Topic == "queens-gambit") { Move(3, 6, 3, 4); Move(3, 1, 3, 3); Move(2, 6, 2, 4); }
            if (Topic == "london") { Move(3, 6, 3, 4); Move(3, 1, 3, 3); Move(2, 7, 5, 4); }
        }
        var font = GetThemeDefaultFont();
        foreach (var (col, row, piece, white) in pieces)
        {
            var center = new Vector2((col + .5f) * cell, (row + .5f) * cell);
            var selected = Topic switch { "pawn" => "P", "knight" => "N", "bishop" => "B", "rook" => "R", "queen" => "Q", "king" => "K", _ => "" };
            if (white && piece == selected) DrawCircle(center, cell * .46f, new Color("#4fc3f7"));
            DrawCircle(center, cell * .37f, white ? new Color("#f9f5e9") : new Color("#171a25"));
            DrawString(font, center + new Vector2(-cell * .18f, cell * .20f), piece,
                HorizontalAlignment.Left, cell, Math.Max(12, (int)(cell * .62f)), white ? new Color("#1a1d28") : new Color("#faf4e3"));
        }
    }
}
