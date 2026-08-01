using System;
using System.Collections.Generic;
using FontStashSharp;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace CosmicChess.UI;

public class Menu : IDisposable
{
    private readonly List<TextBox> _items = new();
    private readonly GraphicsDevice _graphicsDevice;

    public int SelectedIndex { get; set; } = -1;
    public int HoveredIndex { get; set; } = -1;

    public IReadOnlyList<TextBox> Items => _items;

    public Menu(GraphicsDevice graphicsDevice, IEnumerable<string> labels, DynamicSpriteFont font, Rectangle bounds, int itemHeight = 32)
    {
        _graphicsDevice = graphicsDevice;
        Rebuild(labels, font, bounds, itemHeight);
    }

    public void Rebuild(IEnumerable<string> labels, DynamicSpriteFont font, Rectangle bounds, int itemHeight = 32)
    {
        DisposeItems();

        int y = bounds.Y;
        foreach (string label in labels)
        {
            Vector2 size = font.MeasureString(label);
            int width = Math.Max(bounds.Width, (int)size.X + 16);
            Rectangle itemBounds = new(bounds.X, y, width, itemHeight);

            TextBox item = new(_graphicsDevice)
            {
                Bounds = itemBounds,
                Text = label,
                TextColor = Color.White,
                BackgroundColor = Color.Transparent,
                Padding = 4
            };

            _items.Add(item);
            y += itemHeight;
        }
    }

    public void Update(MouseState mouse)
    {
        HoveredIndex = -1;
        Point point = mouse.Position;
        for (int i = 0; i < _items.Count; i++)
        {
            if (_items[i].Bounds.Contains(point))
            {
                HoveredIndex = i;
                if (mouse.LeftButton == ButtonState.Pressed)
                {
                    SelectedIndex = i;
                }

                break;
            }
        }
    }

    public void Draw(SpriteBatch spriteBatch, DynamicSpriteFont font)
    {
        for (int i = 0; i < _items.Count; i++)
        {
            string prefix = i == HoveredIndex ? "> " : string.Empty;
            _items[i].Text = prefix + GetBaseLabel(i);
            _items[i].Draw(spriteBatch, font);
        }
    }

    private string GetBaseLabel(int index)
    {
        string text = _items[index].Text;
        if (text.StartsWith("> "))
            return text.Substring(2);
        return text;
    }

    private void DisposeItems()
    {
        foreach (TextBox item in _items)
        {
            item.Dispose();
        }

        _items.Clear();
    }

    public void Dispose()
    {
        DisposeItems();
    }
}
