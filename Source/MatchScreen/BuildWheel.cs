using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Utopic;

internal sealed class BuildWheel : IDisposable
{
    public const float OpeningSeconds = 0.2f;
    private const int Radius = 112;
    private const int TileDistance = 70;
    private const int TileSize = 44;
    private const int IconSize = 28;
    private const int RebelChoice = (int)UnitKind.Rebel;
    private static readonly Point[] Directions =
        [new(0, -1), new(1, -1), new(1, 0), new(1, 1), new(0, 1), new(-1, 1), new(-1, 0), new(-1, -1)];
    private const int SpriteStride = 24;
    private static readonly (string Name, UnitKind Kind, Rectangle Icon, Point LabelSide)[] Choices =
    [
        ("CROPS", UnitKind.Crop, new(49, 1, 23, 23), new(0, -1)),
        ("SCHOOL", UnitKind.School, new(121, 1, 23, 23), new(1, -1)),
        ("FACTORY", UnitKind.Factory, new(1, 1, 23, 23), new(1, -1)),
        ("FORT", UnitKind.Fort, new(25, 1, 23, 23), new(1, -1)),
        ("HOUSING", UnitKind.House, new(97, 1, 23, 23), new(0, 1)),
        ("HOSPITAL", UnitKind.Hospital, new(73, 1, 23, 23), new(-1, -1)),
        ("PT BOAT", UnitKind.PatrolBoat, new(97, 26, 23, 23), new(-1, -1)),
        ("FISHING BOAT", UnitKind.FishingBoat, new(1, 26, 23, 23), new(-1, -1)),
        ("REBEL", UnitKind.Rebel, new(145, 1, 23, 23), new(0, -1))
    ];

    private readonly Texture2D atlas;
    private readonly Texture2D icons;
    // Use the free slot next to the black rebel for a tintable copy in both sheets.
    internal static readonly Rectangle RebelMask = new(169, 1, 23, 23);
    private readonly Dictionary<(Texture2D Texture, Rectangle Source), Rectangle[]> breakupBlocks = [];
    private readonly Texture2D pixel;
    private readonly SpriteFont font;
    private readonly int[] labelInkTop = new int[Choices.Length];
    private readonly int leftMargin = Radius, rightMargin = Radius;
    public Point? Target { get; private set; }
    public int? RebelIsland { get; private set; }
    public bool IsOpen => Target.HasValue && purchaseError == null;
    public bool HasKeyboardChoice => IsOpen && keyboardChoice >= 0;
    public Texture2D RaisedAtlas { get; set; }
    private int FirstChoice => RebelIsland.HasValue ? RebelChoice : 0;
    private int ChoiceEnd => RebelIsland.HasValue ? Choices.Length : RebelChoice;
    private TimeSpan openedAt;
    private string purchaseError;
    private TimeSpan errorUntil;
    private int keyboardChoice = -1;

    public BuildWheel(Texture2D atlas, Texture2D pixel, SpriteFont font)
    {
        this.atlas = atlas;
        this.pixel = pixel;
        this.font = font;
        var glyphs = font.GetGlyphs();
        for (int i = 0; i < Choices.Length; i++)
        {
            var choice = Choices[i];
            int top = int.MaxValue;
            foreach (char letter in choice.Name)
                if (letter != ' ') top = Math.Min(top, glyphs[letter].Cropping.Y);
            labelInkTop[i] = top;

            Rectangle tile = TileBounds(Vector2.Zero, Vector2.Zero, i, 1);
            int space = (int)MathF.Ceiling(font.MeasureString(choice.Name).X) + 3;
            if (choice.LabelSide.X < 0) leftMargin = Math.Max(leftMargin, space - tile.Left);
            if (choice.LabelSide.X > 0) rightMargin = Math.Max(rightMargin, space + tile.Right);
        }

        icons = CreateUnitIcons(atlas);
    }

    public static Texture2D CreateUnitIcons(Texture2D atlas)
    {
        // The build icons occupy the top-left corner of the shared atlas.
        var bounds = new Rectangle(0, 0, 8 * SpriteStride, 49);
        var pixels = new Color[bounds.Width * bounds.Height];
        atlas.GetData(0, bounds, pixels, 0, pixels.Length);
        PrepareUnitPixels(pixels, bounds.Width);
        var icons = new Texture2D(atlas.GraphicsDevice, bounds.Width, bounds.Height);
        icons.SetData(pixels);
        return icons;
    }

    internal static void PrepareUnitPixels(Color[] pixels, int stride)
    {
        var islandColor = new Color(209, 193, 139);
        for (int i = 0; i < pixels.Length; i++)
            if (pixels[i] == islandColor)
                pixels[i] = Color.Transparent;

        Rectangle rebel = UnitSprite(UnitKind.Rebel);
        for (int y = 0; y < rebel.Height; y++)
        for (int x = 0; x < rebel.Width; x++)
        {
            byte alpha = pixels[(rebel.Y + y) * stride + rebel.X + x].A;
            pixels[(RebelMask.Y + y) * stride + RebelMask.X + x] = Color.White * (alpha / 255f);
        }
    }

    public void Open(Point cell, TimeSpan now, int? rebelIsland = null)
    {
        Target = cell;
        RebelIsland = rebelIsland;
        openedAt = now;
        purchaseError = null;
        ClearKeyboardChoice();
    }

    public bool Close()
    {
        bool wasOpen = IsOpen;
        Target = null;
        RebelIsland = null;
        purchaseError = null;
        ClearKeyboardChoice();
        return wasOpen;
    }

    public void ShowRejection(Order order, string error, TimeSpan now)
    {
        if (IsOpen) return;
        Open(order.Cell, now, order.Kind == UnitKind.Rebel ? order.Target : null);
        purchaseError = error;
        errorUntil = now + TimeSpan.FromSeconds(1.25);
    }

    public bool Click(Vector2 pointer, Vector2 anchor, Rectangle map, TimeSpan now, Func<UnitKind, string> purchase)
    {
        if (!IsOpen) return false;
        int index = TileAt(pointer, anchor, Center(anchor, map), OpeningProgress(now));
        Choose(index, now, purchase);
        return true;
    }

    public void ClearKeyboardChoice() => keyboardChoice = -1;

    public void MoveKeyboardChoice(Point direction)
    {
        Point current = keyboardChoice switch
        {
            < 0 => Point.Zero,
            RebelChoice => Directions[0],
            _ => Directions[keyboardChoice]
        };
        Point next = new(Math.Clamp(current.X + direction.X, -1, 1), Math.Clamp(current.Y + direction.Y, -1, 1));
        int index = Array.IndexOf(Directions, next);
        keyboardChoice = RebelIsland.HasValue ? (index == 0 ? RebelChoice : -1) : index;
    }

    public void ConfirmKeyboardChoice(TimeSpan now, Func<UnitKind, string> purchase) =>
        Choose(keyboardChoice, now, purchase);

    private void Choose(int index, TimeSpan now, Func<UnitKind, string> purchase)
    {
        if (index < 0)
        {
            Close();
            return;
        }

        purchaseError = purchase(Choices[index].Kind);
        if (purchaseError == null)
            Close();
        else
            errorUntil = now + TimeSpan.FromSeconds(1.25);
    }

    public UnitKind? HoveredChoice(Vector2 pointer, Vector2 anchor, Rectangle map, TimeSpan now, bool keyboardCursor = false)
    {
        if (!IsOpen) return null;
        int index = keyboardCursor ? keyboardChoice : TileAt(pointer, anchor, Center(anchor, map), OpeningProgress(now));
        return index >= 0 ? Choices[index].Kind : null;
    }

    public void Draw(SpriteBatch batch, Vector2 anchor, Rectangle map, Vector2? pointer, TimeSpan now, int islandIndex,
        int structureCount, int gold, float renderScale, bool keyboardCursor = false)
    {
        Vector2 center = Center(anchor, map);
        if (purchaseError != null)
        {
            if (now < errorUntil)
                DrawLabel(batch, purchaseError, center, MatchScreen.IslandColor(islandIndex));
            else
                Close();
            return;
        }

        float progress = OpeningProgress(now);
        if (progress == 0) return;
        int hovered = keyboardCursor ? keyboardChoice : pointer is Vector2 mouse ? TileAt(mouse, anchor, center, progress) : -1;
        for (int i = FirstChoice; i < ChoiceEnd; i++)
        {
            Rectangle tile = TileBounds(anchor, center, i, progress);
            var choice = Choices[i];
            batch.Draw(pixel, tile, Color.Black * ((i == hovered ? 0.83f : 0.65f) * progress));
            if (keyboardCursor && i == hovered)
            {
                Color border = Color.White * progress;
                batch.Draw(pixel, new Rectangle(tile.X, tile.Y, tile.Width, 1), border);
                batch.Draw(pixel, new Rectangle(tile.X, tile.Bottom - 1, tile.Width, 1), border);
                batch.Draw(pixel, new Rectangle(tile.X, tile.Y, 1, tile.Height), border);
                batch.Draw(pixel, new Rectangle(tile.Right - 1, tile.Y, 1, tile.Height), border);
            }
            batch.DrawSprite(icons, UnitSprite(choice.Kind, islandIndex), tile.Center.ToVector2() + new Vector2(0, 5 * progress),
                new Vector2(IconSize * progress), Color.White * progress, renderScale);
            int count = Settlement.IsBoat(choice.Kind) || choice.Kind == UnitKind.Rebel ? 1 :
                Math.Clamp(Settlement.AffordableCount(choice.Kind, gold), 1, Math.Max(1, structureCount));
            string cost = (Settlement.Cost(choice.Kind) * count).ToString();
            float costWidth = font.MeasureString(cost).X;
            float costScale = Math.Min(1, (TileSize - 6) / costWidth) * progress;
            var costPosition = new Vector2(tile.Right - costWidth * costScale - 3 * progress, tile.Top);
            batch.DrawString(font, cost, costPosition, new Color(255, 222, 132) * progress,
                0, Vector2.Zero, costScale, SpriteEffects.None, 0);
        }
        int labelIndex = RebelIsland.HasValue ? RebelChoice : hovered;
        if (labelIndex >= 0)
        {
            Rectangle tile = TileBounds(anchor, center, labelIndex, progress);
            var choice = Choices[labelIndex];
            Vector2 halfLabel = font.MeasureString(choice.Name) / 2;
            Vector2 offset = choice.LabelSide.ToVector2() * (tile.Size.ToVector2() / 2 + halfLabel + new Vector2(3));
            if (choice.LabelSide.X != 0)
                offset.Y = tile.Top - tile.Center.Y + halfLabel.Y - labelInkTop[labelIndex];
            Vector2 labelCenter = Vector2.Clamp(tile.Center.ToVector2() + offset,
                map.Location.ToVector2() + halfLabel, new Vector2(map.Right, map.Bottom) - halfLabel);
            DrawLabel(batch, choice.Name, labelCenter, Color.White * progress);
        }
    }

    private float OpeningProgress(TimeSpan now)
    {
        float remaining = 1 - Math.Clamp((float)(now - openedAt).TotalSeconds / OpeningSeconds, 0, 1);
        return 1 - remaining * remaining * remaining;
    }

    private void DrawLabel(SpriteBatch batch, string label, Vector2 center, Color color)
    {
        batch.DrawString(font, label, Vector2.Round(center - font.MeasureString(label) / 2), color);
    }

    private Vector2 Center(Vector2 point, Rectangle map) =>
        Vector2.Round(Vector2.Clamp(point, new Vector2(map.Left + leftMargin, map.Top + Radius),
            new Vector2(map.Right - rightMargin, map.Bottom - Radius)));

    private static Rectangle TileBounds(Vector2 anchor, Vector2 center, int index, float progress)
    {
        float angle = index * MathHelper.PiOver4 - MathHelper.PiOver2;
        Vector2 destination = center + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * TileDistance;
        Vector2 position = Vector2.Round(Vector2.Lerp(anchor, destination, progress));
        int size = (int)MathF.Round(TileSize * progress);
        return new Rectangle((int)position.X - size / 2, (int)position.Y - size / 2, size, size);
    }

    private int TileAt(Vector2 pointer, Vector2 anchor, Vector2 center, float progress)
    {
        for (int i = ChoiceEnd - 1; i >= FirstChoice; i--)
            if (TileBounds(anchor, center, i, progress).Contains(pointer)) return i;
        return -1;
    }

    public static Rectangle UnitSprite(UnitKind kind, int islandIndex = 0)
    {
        // Each boat type has four consecutive sprites in island order.
        Rectangle source = Choices[(int)kind].Icon;
        if (Settlement.IsBoat(kind)) source.X += islandIndex * SpriteStride;
        return source;
    }

    public void DrawUnit(SpriteBatch batch, UnitKind kind, Vector2 center, float size, float renderScale, bool preview = false,
        Color? rebelColor = null)
    {
        // The rebel's transparent icon lets the tile flash show through around it.
        Texture2D spriteSheet = RaisedAtlas ?? (preview || kind == UnitKind.Rebel ? icons : atlas);
        Rectangle source = kind == UnitKind.Rebel && rebelColor.HasValue ? RebelMask : UnitSprite(kind);
        Color tint = rebelColor ?? Color.White;
        batch.DrawSprite(spriteSheet, source, center, new Vector2(size), preview ? tint * 0.55f : tint, renderScale);
    }

    internal static SpriteEffects BoatEffects(UnitKind kind, bool facesLeft) =>
        kind == UnitKind.FishingBoat && facesLeft ? SpriteEffects.FlipHorizontally : SpriteEffects.None;

    public void DrawBoat(SpriteBatch batch, UnitKind kind, Vector2 center, float size, float renderScale,
        int islandIndex, bool facesLeft)
    {
        Rectangle source = UnitSprite(kind, islandIndex);
        batch.DrawSprite(RaisedAtlas ?? atlas, source, center, new Vector2(size), Color.White, renderScale,
            BoatEffects(kind, facesLeft));
    }

    public void DrawDestruction(SpriteBatch batch, UnitKind kind, Vector2 center, float size, SpriteBreakup breakup,
        int islandIndex = 0, bool facesLeft = false, Color? rebelColor = null)
    {
        bool boat = Settlement.IsBoat(kind);
        Texture2D texture = RaisedAtlas ?? (boat ? atlas : icons);
        Rectangle source = kind == UnitKind.Rebel && rebelColor.HasValue ? RebelMask : UnitSprite(kind, islandIndex);
        breakup.Draw(batch, texture, source, BreakupBlocks(texture, source, boat), center, size,
            kind == UnitKind.FishingBoat && facesLeft, rebelColor);
    }

    public ReadOnlySpan<Rectangle> BreakupBlocks(Texture2D texture, Rectangle source, bool boat)
    {
        var sprite = (texture, source);
        if (!breakupBlocks.TryGetValue(sprite, out Rectangle[] blocks))
            breakupBlocks[sprite] = blocks = SpriteBreakup.ReadBlocks(texture, source, boat);
        return blocks;
    }

    public void Dispose()
    {
        icons.Dispose();
    }
}
