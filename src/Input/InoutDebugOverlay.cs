using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input.Touch;

namespace ZeEngine.Input;

/// <summary>
/// An on-screen readout of what the game receives from the mouse and the touch screen, for working out why a
/// click or tap does nothing (typically on a phone emulator). Turn it on with <c>Core.ShowInputDebug = true</c>.
///
/// It draws a red cross at every finger the platform reports, a green cross where the engine's pointer is (what
/// menus react to), and a blue cross at the mouse. Reading it:
///   - no red cross when you click: the platform never delivers the click as a touch.
///   - a red cross, but in the wrong place: a coordinate problem (compare "Window" and "TouchPanel display").
///   - crosses are right but a menu ignores them: the problem is in the scene, not the input.
/// </summary>
internal static class InputDebugOverlay
{
    private static int s_pressesSeen;
    private static int s_touchesSeen;
    private static int s_lastFrame = -1;

    public static void Draw(SpriteBatch spriteBatch, SpriteFont font, Texture2D pixel, int frame)
    {
        if (font == null || pixel == null) return;

        var input = Core.Input;
        var touch = input.Touch;
        var pointer = input.Pointer;
        var mouse = input.Mouse;

        // Count each frame once (Draw can run more than once per update).
        if (frame != s_lastFrame)
        {
            s_lastFrame = frame;
            if (pointer.WasPressed) s_pressesSeen++;
            foreach (var t in touch.Current)
                if (t.State == TouchLocationState.Pressed) s_touchesSeen++;
        }

        string platform = OperatingSystem.IsAndroid() ? "Android" : OperatingSystem.IsIOS() ? "iOS" : "Desktop";
        var lines = new List<string>
        {
            $"INPUT  {platform}  touch screen: {(touch.IsAvailable ? "yes" : "no")}  emulate with mouse: {(touch.EmulateWithMouse ? "on" : "off")}",
            $"Window {Core.WindowWidth}x{Core.WindowHeight}   Virtual {Core.Screen.Width}x{Core.Screen.Height}   TouchPanel display {TouchPanel.DisplayWidth}x{TouchPanel.DisplayHeight}",
            $"Fingers now: {touch.Count}   touches ever started: {s_touchesSeen}   pointer presses seen: {s_pressesSeen}",
        };

        foreach (var t in touch.Current)
            lines.Add($"  finger {t.Id}  {t.State}  x={t.Position.X:0} y={t.Position.Y:0}");

        Vector2 virtualPosition = pointer.VirtualPosition;
        lines.Add($"Pointer: {(pointer.IsTouch ? "FINGER" : "mouse")}  x={pointer.Position.X:0} y={pointer.Position.Y:0}  virtual {virtualPosition.X:0},{virtualPosition.Y:0}  down={pointer.IsDown} pressed={pointer.WasPressed}");
        lines.Add($"Mouse: x={mouse.X} y={mouse.Y}  left={(mouse.IsButtonDown(MouseButton.Left) ? "DOWN" : "up")}");

        float scale = Math.Max(0.3f, Core.WindowHeight / 720f * 0.3f);
        float lineHeight = font.LineSpacing * scale;
        float width = 0;
        foreach (var line in lines) width = Math.Max(width, font.MeasureString(line).X * scale);
        var panel = new Rectangle(8, Core.WindowHeight - (int)(lineHeight * lines.Count) - 16, (int)width + 16, (int)(lineHeight * lines.Count) + 12);

        spriteBatch.Begin(samplerState: SamplerState.PointClamp);
        spriteBatch.Draw(pixel, panel, Color.Black * 0.75f);

        for (int i = 0; i < lines.Count; i++)
            spriteBatch.DrawString(font, lines[i], new Vector2(panel.X + 8, panel.Y + 6 + i * lineHeight), Color.White, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);

        foreach (var t in touch.Current) Cross(spriteBatch, pixel, t.Position, Color.Red, 30);
        Cross(spriteBatch, pixel, pointer.Position, Color.Lime, 18);
        Cross(spriteBatch, pixel, new Vector2(mouse.X, mouse.Y), Color.DeepSkyBlue, 10);

        spriteBatch.End();
    }

    private static void Cross(SpriteBatch spriteBatch, Texture2D pixel, Vector2 position, Color color, int arm)
    {
        int x = (int)position.X, y = (int)position.Y;
        spriteBatch.Draw(pixel, new Rectangle(x - arm, y - 1, arm * 2 + 1, 3), color);
        spriteBatch.Draw(pixel, new Rectangle(x - 1, y - arm, 3, arm * 2 + 1), color);
    }
}