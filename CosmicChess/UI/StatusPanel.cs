using System;
using System.Collections.Generic;
using System.IO;
using FontStashSharp;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace CosmicChess.UI;

public class StatusPanel : IDisposable
{
    private readonly GraphicsDevice _graphicsDevice;
    private readonly Func<IEnumerable<string>> _dataProvider;
    private readonly int _fontSize;
    private readonly Rectangle _bounds;
    private readonly List<TextBox> _rows = new();

    public IReadOnlyList<TextBox> Rows => _rows;

    public StatusPanel(GraphicsDevice graphicsDevice, Func<IEnumerable<string>> dataProvider, int fontSize, Rectangle bounds)
    {
        _graphicsDevice = graphicsDevice;
        _dataProvider = dataProvider;
        _fontSize = fontSize;
        _bounds = bounds;
    }

    public void Refresh()
    {
        DisposeRows();

        IEnumerable<string> data = _dataProvider();
        using FontSystemManager manager = new();
        manager.Initialize(_graphicsDevice);
        SpriteFontBase font = manager.GetFont(_fontSize);
        int y = _bounds.Y;

        foreach (string line in data)
        {
            Vector2 size = font.MeasureString(line);
            int height = (int)size.Y + 8;
            int width = Math.Max(_bounds.Width, (int)size.X + 16);

            TextBox row = new(_graphicsDevice)
            {
                Bounds = new Rectangle(_bounds.X, y, width, height),
                Text = line,
                TextColor = Color.White,
                BackgroundColor = Color.Transparent,
                Padding = 4
            };

            _rows.Add(row);
            y += height;
        }
    }

    public void Draw(SpriteBatch spriteBatch, DynamicSpriteFont font)
    {
        foreach (TextBox row in _rows)
        {
            row.Draw(spriteBatch, font);
        }
    }

    private void DisposeRows()
    {
        foreach (TextBox row in _rows)
        {
            row.Dispose();
        }

        _rows.Clear();
    }

    public void Dispose()
    {
        DisposeRows();
    }
}
