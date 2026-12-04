using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ZeEngine.Input;

namespace ZeEngine.UI;

/// <summary>
/// A vertical list of rows (buttons, toggles, sliders, choices, key bindings) that works with keyboard,
/// gamepad, mouse and touch, scrolls when it has more rows than fit, and shares one look. The options screen
/// is built from it, and you can use it for your own menus:
///
///   _menu = new Menu { Font = font, Bounds = new Rectangle(100, 100, 400, 300) };
///   _menu.Items.Add(new MenuButton("Play", StartGame));
///   _menu.Items.Add(new MenuToggle("Music", () => music, v => music = v));
///   _menu.Cancelled += GoBack;
///
///   Update: _menu.Update(gameTime);
///   Draw:   _menu.Draw(spriteBatch);     // call it outside Begin/End; it begins and ends the batch itself
///
/// All positions are in virtual-resolution pixels (the space scenes draw in).
/// </summary>
public sealed class Menu
{
    private static readonly RasterizerState ScissorRasterizer = new() { ScissorTestEnable = true, CullMode = CullMode.None };

    private readonly List<MenuItem> _visible = new();
    private float _scroll;
    private bool _keyChanged;

    // Hold-to-repeat for navigation.
    private Repeater _repeatUp, _repeatDown, _repeatLeft, _repeatRight;

    // Pointer interaction.
    private MenuItem _pressedItem;
    private Vector2 _pressPosition;
    private bool _scrolling;
    private MenuItem _draggedSlider;

    private MenuKeyBind _listening;

    /// <summary>The rows. Add and remove freely.</summary>
    public List<MenuItem> Items { get; } = new();

    /// <summary>Where the menu is drawn, in virtual pixels. Rows beyond the bottom scroll.</summary>
    public Rectangle Bounds { get; set; }

    public SpriteFont Font { get; set; }

    /// <summary>Text size multiplier for <see cref="Font"/>.</summary>
    public float TextScale { get; set; } = 0.6f;

    /// <summary>Height of one row in pixels. Zero means "work it out from the font".</summary>
    public int RowHeight { get; set; }

    /// <summary>Space at the left and right inside a row.</summary>
    public int Padding { get; set; } = 14;

    public Color TextColor { get; set; } = Color.White;
    public Color DisabledColor { get; set; } = new Color(110, 116, 130);
    public Color AccentColor { get; set; } = new Color(255, 205, 80);
    public Color HeaderColor { get; set; } = new Color(130, 190, 255);
    public Color SelectionColor { get; set; } = new Color(255, 255, 255, 28);

    /// <summary>The highlighted row.</summary>
    public MenuItem Selected { get; set; }

    /// <summary>True while waiting for a key press to rebind. The scene should leave Escape alone then.</summary>
    public bool IsCapturing => _listening != null;

    /// <summary>A value changed (also fires continuously while a slider is dragged). Apply the change here.</summary>
    public event Action Changed;

    /// <summary>A change is finished (a toggle flipped, a slider let go, a key rebound). Save here.</summary>
    public event Action Committed;

    /// <summary>The player pressed Cancel (Esc / B) while not rebinding.</summary>
    public event Action Cancelled;

    // ------------------------------------------------------------ Layout helpers

    private int EffectiveRowHeight => RowHeight > 0
        ? RowHeight
        : Math.Max(8, (int)MathF.Round((Font?.LineSpacing ?? 16) * TextScale * 1.7f));

    private void RefreshVisible()
    {
        _visible.Clear();
        foreach (var item in Items)
            if (item.Visible) _visible.Add(item);

        if (Selected == null || !_visible.Contains(Selected) || !Selected.Selectable || !Selected.Enabled)
            Selected = FindSelectable(-1, 1);
    }

    private MenuItem FindSelectable(int startIndex, int direction)
    {
        int count = _visible.Count;
        for (int step = 1; step <= count; step++)
        {
            int index = ((startIndex + direction * step) % count + count) % count;
            var item = _visible[index];
            if (item.Selectable && item.Enabled) return item;
        }
        return null;
    }

    private float TotalHeight => _visible.Count * EffectiveRowHeight;

    private float MaxScroll => Math.Max(0f, TotalHeight - Bounds.Height);

    private Rectangle RowRect(int index) =>
        new(Bounds.X, (int)(Bounds.Y + index * EffectiveRowHeight - _scroll), Bounds.Width, EffectiveRowHeight);

    private int RowIndexAt(Vector2 point)
    {
        if (!Bounds.Contains(point.ToPoint())) return -1;

        int index = (int)MathF.Floor((point.Y - Bounds.Y + _scroll) / EffectiveRowHeight);
        return index >= 0 && index < _visible.Count ? index : -1;
    }

    // The slider bar sits left of the value text, with the same size and place in every row so they line up.
    private Rectangle SliderRect(Rectangle row)
    {
        float valueWidth = Font.MeasureString("100%").X * TextScale;
        int barWidth = Math.Max(40, (int)(row.Width * 0.28f));
        int right = row.Right - Padding - (int)valueWidth - 12;
        int height = Math.Max(4, row.Height / 5);
        return new Rectangle(right - barWidth, row.Center.Y - height / 2, barWidth, height);
    }

    private void EnsureSelectedVisible()
    {
        int index = _visible.IndexOf(Selected);
        if (index < 0) return;

        float top = index * EffectiveRowHeight;
        float bottom = top + EffectiveRowHeight;

        if (top < _scroll) _scroll = top;
        else if (bottom > _scroll + Bounds.Height) _scroll = bottom - Bounds.Height;

        _scroll = Math.Clamp(_scroll, 0f, MaxScroll);
    }

    /// <summary>Selects the first row that can be selected.</summary>
    public void SelectFirst()
    {
        RefreshVisible();
        Selected = FindSelectable(-1, 1);
        _scroll = 0f;
    }

    // ------------------------------------------------------------ Update

    public void Update(GameTime gameTime)
    {
        if (Font == null) return;

        float dt = (float)gameTime.ElapsedGameTime.TotalSeconds;
        var actions = Core.Input.Actions;
        var pointer = Core.Input.Pointer;

        RefreshVisible();

        if (_listening != null)
        {
            UpdateListening(pointer);
            return;
        }

        // Keyboard, gamepad.
        if (_repeatUp.Poll(actions[UiActions.Up], dt)) MoveSelection(-1);
        if (_repeatDown.Poll(actions[UiActions.Down], dt)) MoveSelection(1);
        // Holding left/right keeps changing a slider; save once when the button is let go, not on every step.
        bool changedNow = false;
        if (_repeatLeft.Poll(actions[UiActions.Left], dt)) changedNow |= Selected?.OnLeft() ?? false;
        if (_repeatRight.Poll(actions[UiActions.Right], dt)) changedNow |= Selected?.OnRight() ?? false;

        if (changedNow)
        {
            _keyChanged = true;
            Changed?.Invoke();
        }

        if (_keyChanged && !actions[UiActions.Left].IsDown && !actions[UiActions.Right].IsDown)
        {
            _keyChanged = false;
            Committed?.Invoke();
        }

        if (actions[UiActions.Confirm].WasPressed && Selected != null) Activate(Selected);

        if (actions[UiActions.Cancel].WasPressed) Cancelled?.Invoke();

        UpdatePointer(pointer);
        EnsureSelectedVisibleAfterNavigation();
    }

    private bool _selectionMoved;

    private void EnsureSelectedVisibleAfterNavigation()
    {
        // Don't fight the player while they scroll with the wheel or a finger; only follow keyboard/gamepad moves.
        if (_selectionMoved) EnsureSelectedVisible();
        _selectionMoved = false;
        _scroll = Math.Clamp(_scroll, 0f, MaxScroll);
    }

    private void MoveSelection(int direction)
    {
        int current = _visible.IndexOf(Selected);
        var next = FindSelectable(current, direction);
        if (next != null && next != Selected)
        {
            Selected = next;
            _selectionMoved = true;
        }
    }

    private void Activate(MenuItem item)
    {
        if (!item.Enabled) return;

        if (item is MenuKeyBind keyBind)
        {
            keyBind.IsListening = true;
            _listening = keyBind;
            return;
        }

        Notify(item.OnActivate(), committed: true);
    }

    private void Notify(bool changed, bool committed)
    {
        if (!changed) return;
        Changed?.Invoke();
        if (committed) Committed?.Invoke();
    }

    private void UpdateListening(PointerInfo pointer)
    {
        var input = Core.Input;

        // Escape always backs out. A tap also backs out on touch screens, where there is no Escape.
        if (input.Keyboard.WasKeyJustPressed(Microsoft.Xna.Framework.Input.Keys.Escape) ||
            (pointer.IsTouch && pointer.WasPressed))
        {
            StopListening();
            return;
        }

        if (input.TryCaptureBinding(_listening.Device, out InputBinding binding))
        {
            input.Actions.Rebind(_listening.ActionName, binding);
            OptionsService.Instance.CaptureBindings();
            StopListening();
            Changed?.Invoke();
            Committed?.Invoke();
        }
    }

    private void StopListening()
    {
        if (_listening != null) _listening.IsListening = false;
        _listening = null;
    }

    private void UpdatePointer(PointerInfo pointer)
    {
        Vector2 position = pointer.VirtualPosition;

        // Mouse hover selects, like a desktop menu. (Not for touch: there is no hover.)
        if (!pointer.IsTouch && pointer.Delta != Vector2.Zero && _draggedSlider == null && !pointer.IsDown)
        {
            int hover = RowIndexAt(position);
            if (hover >= 0 && _visible[hover].Selectable && _visible[hover].Enabled)
                Selected = _visible[hover];
        }

        // Mouse wheel scrolls while the cursor is over the list.
        if (pointer.ScrollDelta != 0 && Bounds.Contains(position.ToPoint()))
        {
            _scroll = Math.Clamp(_scroll - pointer.ScrollDelta / 120f * EffectiveRowHeight * 2f, 0f, MaxScroll);
        }

        if (pointer.WasPressed && Bounds.Contains(position.ToPoint()))
        {
            int index = RowIndexAt(position);
            var item = index >= 0 ? _visible[index] : null;

            _pressedItem = item;
            _pressPosition = position;
            _scrolling = false;
            _draggedSlider = null;

            if (item != null && item.Selectable && item.Enabled)
            {
                Selected = item;

                // A slider reacts immediately and follows the finger.
                if (item.SliderFraction != null && SliderRect(RowRect(index)).Grown(8, 14).Contains(position.ToPoint()))
                {
                    _draggedSlider = item;
                    Notify(item.SetFraction(SliderFraction(index, position)), committed: false);
                }
            }
        }
        else if (pointer.IsDown && _pressedItem != null)
        {
            if (_draggedSlider != null)
            {
                int index = _visible.IndexOf(_draggedSlider);
                if (index >= 0) Notify(_draggedSlider.SetFraction(SliderFraction(index, position)), committed: false);
            }
            else
            {
                // Dragging a finger (or the mouse) up or down scrolls instead of activating the row.
                if (!_scrolling && MathF.Abs(position.Y - _pressPosition.Y) > 10f && MaxScroll > 0f) _scrolling = true;
                if (_scrolling) _scroll = Math.Clamp(_scroll - pointer.VirtualDelta.Y, 0f, MaxScroll);
            }
        }

        if (pointer.WasReleased)
        {
            if (_draggedSlider != null)
            {
                Committed?.Invoke();
            }
            else if (!_scrolling && _pressedItem != null)
            {
                int index = RowIndexAt(position);
                if (index >= 0 && _visible[index] == _pressedItem && _pressedItem.Selectable)
                    Activate(_pressedItem);
            }

            _pressedItem = null;
            _draggedSlider = null;
            _scrolling = false;
        }
    }

    private float SliderFraction(int index, Vector2 position)
    {
        Rectangle bar = SliderRect(RowRect(index));
        return (position.X - bar.X) / Math.Max(1f, bar.Width);
    }

    // ------------------------------------------------------------ Draw

    /// <summary>Draws the menu. Call it outside SpriteBatch Begin/End; it manages the batch itself so it can clip.</summary>
    public void Draw(SpriteBatch spriteBatch)
    {
        if (Font == null) return;

        RefreshVisible();

        GraphicsDevice device = spriteBatch.GraphicsDevice;
        Rectangle previousScissor = device.ScissorRectangle;
        device.ScissorRectangle = Rectangle.Intersect(Bounds, device.Viewport.Bounds);

        spriteBatch.Begin(samplerState: SamplerState.PointClamp, rasterizerState: ScissorRasterizer);

        for (int i = 0; i < _visible.Count; i++)
        {
            Rectangle row = RowRect(i);
            if (row.Bottom < Bounds.Top || row.Top > Bounds.Bottom) continue;
            DrawRow(spriteBatch, _visible[i], row);
        }

        DrawScrollBar(spriteBatch);

        spriteBatch.End();
        device.ScissorRectangle = previousScissor;
    }

    private void DrawRow(SpriteBatch sb, MenuItem item, Rectangle row)
    {
        bool selected = item == Selected;
        bool enabled = item.Enabled;

        if (item is MenuHeader)
        {
            DrawText(sb, item.Label, row.X + Padding, row, HeaderColor);
            sb.Draw(Core.Pixel, new Rectangle(row.X + Padding, row.Bottom - 3, row.Width - Padding * 2, 1), HeaderColor * 0.5f);
            return;
        }

        if (selected)
        {
            sb.Draw(Core.Pixel, row, SelectionColor);
            sb.Draw(Core.Pixel, new Rectangle(row.X, row.Y + 2, 3, row.Height - 4), AccentColor);
        }

        Color text = !enabled ? DisabledColor : selected ? AccentColor : TextColor;
        DrawText(sb, item.Label, row.X + Padding, row, text);

        string value = item.ValueText;
        float? fraction = item.SliderFraction;
        float valueRight = row.Right - Padding;

        if (fraction != null)
        {
            Rectangle bar = SliderRect(row);
            sb.Draw(Core.Pixel, bar, new Color(60, 66, 84));
            int filled = (int)(bar.Width * Math.Clamp(fraction.Value, 0f, 1f));
            sb.Draw(Core.Pixel, new Rectangle(bar.X, bar.Y, filled, bar.Height), enabled ? (selected ? AccentColor : new Color(150, 200, 255)) : DisabledColor);
            sb.Draw(Core.Pixel, new Rectangle(bar.X + filled - 2, bar.Y - 3, 4, bar.Height + 6), enabled ? Color.White : DisabledColor);
        }

        if (value != null)
        {
            if (item.ShowsArrows && selected && enabled) value = "< " + value + " >";

            Vector2 size = Font.MeasureString(value) * TextScale;
            Color valueColor = !enabled ? DisabledColor : selected ? AccentColor : new Color(200, 210, 230);
            DrawText(sb, value, (int)(valueRight - size.X), row, valueColor);
        }
    }

    private void DrawText(SpriteBatch sb, string text, int x, Rectangle row, Color color)
    {
        if (string.IsNullOrEmpty(text)) return;

        float height = Font.MeasureString(text).Y * TextScale;
        var position = new Vector2(x, MathF.Round(row.Y + (row.Height - height) / 2f));
        sb.DrawString(Font, text, position, color, 0f, Vector2.Zero, TextScale, SpriteEffects.None, 0f);
    }

    private void DrawScrollBar(SpriteBatch sb)
    {
        if (MaxScroll <= 0f) return;

        float visibleRatio = Bounds.Height / TotalHeight;
        int barHeight = Math.Max(16, (int)(Bounds.Height * visibleRatio));
        int barY = Bounds.Y + (int)((Bounds.Height - barHeight) * (_scroll / MaxScroll));

        sb.Draw(Core.Pixel, new Rectangle(Bounds.Right - 4, Bounds.Y, 3, Bounds.Height), new Color(255, 255, 255, 24));
        sb.Draw(Core.Pixel, new Rectangle(Bounds.Right - 4, barY, 3, barHeight), new Color(255, 255, 255, 110));
    }

    // ------------------------------------------------------------ Hold-to-repeat

    private struct Repeater
    {
        private float _timer;

        /// <summary>True on the press, then again repeatedly while the action is held.</summary>
        public bool Poll(InputAction action, float dt)
        {
            if (action.WasPressed)
            {
                _timer = 0.4f;
                return true;
            }

            if (action.IsDown)
            {
                _timer -= dt;
                if (_timer <= 0f)
                {
                    _timer = 0.07f;
                    return true;
                }
                return false;
            }

            _timer = 0f;
            return false;
        }
    }
}

internal static class RectangleExtensions
{
    /// <summary>A copy grown by the given amount on every side (a more forgiving touch target).</summary>
    public static Rectangle Grown(this Rectangle rectangle, int horizontal, int vertical)
    {
        rectangle.Inflate(horizontal, vertical);
        return rectangle;
    }
}
