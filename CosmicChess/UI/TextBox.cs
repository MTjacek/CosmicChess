using System;
using System.Collections.Generic;
using FontStashSharp;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace CosmicChess.UI;

public class TextBox : IDisposable
{
    // Shared 1x1 white texture used as the background quad for all TextBox instances.
    // Thread-safety is not implemented for the reference count; the assumption is that
    // all TextBox instances are created and disposed on the same thread (typically the
    // main/UI thread) and not concurrently across multiple threads.
    private static Texture2D _sharedPixelTexture;
    private static int _sharedRefCount;
    private static GraphicsDevice _sharedGraphicsDevice;

    private bool _disposed;

    public Rectangle Bounds { get; set; }
    public string Text { get; set; } = "";
    public Color TextColor { get; set; } = Color.White;
    public Color BackgroundColor { get; set; } = Color.Black * 0.5f;
    public int Padding { get; set; } = 4;

    public TextBox(GraphicsDevice graphicsDevice)
    {
        if (_sharedPixelTexture == null)
        {
            _sharedGraphicsDevice = graphicsDevice;
            _sharedPixelTexture = new Texture2D(graphicsDevice, 1, 1);
            _sharedPixelTexture.SetData(new[] { Color.White });
            _sharedRefCount = 1;
        }
        else
        {
            if (_sharedGraphicsDevice != graphicsDevice)
            {
                throw new InvalidOperationException(
                    "TextBox shared texture was created with a different GraphicsDevice.");
            }

            _sharedRefCount++;
        }
    }

    public static List<string> WrapText(DynamicSpriteFont font, string text, float maxWidth)
    {
        List<string> lines = new();
        if (string.IsNullOrEmpty(text))
        {
            lines.Add(string.Empty);
            return lines;
        }

        string[] paragraphs = text.Split('\n');
        foreach (string paragraph in paragraphs)
        {
            if (string.IsNullOrEmpty(paragraph))
            {
                lines.Add(string.Empty);
                continue;
            }

            string[] words = paragraph.Split(' ');
            string currentLine = words[0];
            for (int i = 1; i < words.Length; i++)
            {
                string testLine = currentLine + " " + words[i];
                Vector2 size = font.MeasureString(testLine);
                if (size.X > maxWidth)
                {
                    lines.Add(currentLine);
                    currentLine = words[i];
                }
                else
                {
                    currentLine = testLine;
                }
            }

            lines.Add(currentLine);
        }

        return lines;
    }

    public void Draw(SpriteBatch spriteBatch, DynamicSpriteFont font)
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(TextBox));

        spriteBatch.Draw(_sharedPixelTexture, Bounds, BackgroundColor);

        float maxWidth = Bounds.Width - Padding * 2;
        if (maxWidth <= 0)
            maxWidth = Bounds.Width;

        List<string> lines = WrapText(font, Text, maxWidth);
        Vector2 position = new(Bounds.X + Padding, Bounds.Y + Padding);

        foreach (string line in lines)
        {
            spriteBatch.DrawString(font, line, position, TextColor);
            position.Y += font.MeasureString(line).Y;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _sharedRefCount--;
        if (_sharedRefCount <= 0 && _sharedPixelTexture != null)
        {
            _sharedPixelTexture.Dispose();
            _sharedPixelTexture = null;
            _sharedGraphicsDevice = null;
            _sharedRefCount = 0;
        }
    }
}
