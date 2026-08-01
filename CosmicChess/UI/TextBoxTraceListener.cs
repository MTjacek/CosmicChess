using System;
using System.Collections.Generic;
using System.Diagnostics;
using FontStashSharp;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace CosmicChess.UI;

public class TextBoxTraceListener : TraceListener, IDisposable
{
    private readonly GraphicsDevice _graphicsDevice;
    private readonly int _fontSize;
    private readonly Rectangle _bounds;
    private readonly int _maxLines;
    private readonly Queue<string> _lines = new();
    private TextBox _textBox;
    private DynamicSpriteFont _font;

    public TextBox TextBox => _textBox;

    public TextBoxTraceListener(GraphicsDevice graphicsDevice, int fontSize, Rectangle bounds, int maxLines = 100)
    {
        _graphicsDevice = graphicsDevice;
        _fontSize = fontSize;
        _bounds = bounds;
        _maxLines = maxLines;
        _textBox = new TextBox(graphicsDevice)
        {
            Bounds = bounds,
            TextColor = Color.LightGreen,
            BackgroundColor = Color.Black * 0.6f,
            Padding = 4
        };
    }

    public void SetFont(DynamicSpriteFont font)
    {
        _font = font;
    }

    public override void Write(string message)
    {
        if (string.IsNullOrEmpty(message))
            return;

        // Append to the last line if one exists; otherwise start a new line.
        if (_lines.Count == 0)
        {
            _lines.Enqueue(message);
        }
        else
        {
            string[] array = _lines.ToArray();
            array[^1] += message;
            _lines.Clear();
            foreach (string line in array)
            {
                _lines.Enqueue(line);
            }
        }

        RebuildText();
    }

    public override void WriteLine(string message)
    {
        _lines.Enqueue(message ?? string.Empty);
        while (_lines.Count > _maxLines)
        {
            _lines.Dequeue();
        }

        RebuildText();
    }

    public void Draw(SpriteBatch spriteBatch)
    {
        if (_font != null && _textBox != null)
        {
            _textBox.Draw(spriteBatch, _font);
        }
    }

    public new void Dispose()
    {
        _textBox?.Dispose();
        _textBox = null;
        base.Dispose();
    }

    private void RebuildText()
    {
        if (_textBox == null)
            return;

        _textBox.Text = string.Join("\n", _lines);
    }
}
