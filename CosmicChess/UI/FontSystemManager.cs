using System;
using System.IO;
using FontStashSharp;
using Microsoft.Xna.Framework.Graphics;

namespace CosmicChess.UI;

public class FontSystemManager : IDisposable
{
    public FontSystem FontSystem { get; private set; }

    public void Initialize(GraphicsDevice graphicsDevice)
    {
        FontSystem = new FontSystem();
        string fontPath = Path.Combine(AppContext.BaseDirectory, "Content", "Fonts", "times.ttf");
        FontSystem.AddFont(File.ReadAllBytes(fontPath));
    }

    public SpriteFontBase GetFont(int size)
    {
        return FontSystem.GetFont(size);
    }

    public void Dispose()
    {
        FontSystem?.Dispose();
        FontSystem = null;
    }
}
