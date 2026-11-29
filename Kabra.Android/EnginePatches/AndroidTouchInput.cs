using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Microsoft.Xna.Framework.Input.Touch;
using System.Collections.Generic;

namespace Intersect.Client.MonoGame.Input;

/// <summary>Android: separate left movement, right mouse, and text inputs.</summary>
internal static class AndroidTouchInput
{
    private static readonly object Sync = new();
    private static readonly HashSet<Keys> VirtualKeys = new();
    private static readonly Queue<string> TextQueue = new();
    private static bool _leftPressed, _rightPressed, _virtualPointerReady;
    private static float _cursorX, _cursorY;

    internal static void SetVirtualKey(Keys key, bool pressed)
    {
        lock (Sync)
        {
            var mirrored = key switch {
                Keys.W => Keys.Up, Keys.A => Keys.Left,
                Keys.S => Keys.Down, Keys.D => Keys.Right,
                _ => key
            };
            if (pressed) { VirtualKeys.Add(key); VirtualKeys.Add(mirrored); }
            else { VirtualKeys.Remove(key); VirtualKeys.Remove(mirrored); }
        }
    }
    internal static void SetMouseButton(bool right, bool pressed)
    {
        lock (Sync) { if (right) _rightPressed = pressed; else _leftPressed = pressed; }
    }
    internal static void MoveVirtualPointer(float dx, float dy, int screenWidth, int screenHeight)
    {
        if (screenWidth <= 0 || screenHeight <= 0) return;
        lock (Sync)
        {
            if (!_virtualPointerReady)
            {
                _cursorX = screenWidth * .68f;
                _cursorY = screenHeight * .47f;
                _virtualPointerReady = true;
            }
            _cursorX = Math.Clamp(_cursorX + dx * 1.35f, 0, screenWidth - 1);
            _cursorY = Math.Clamp(_cursorY + dy * 1.35f, 0, screenHeight - 1);
        }
    }
    internal static void QueueText(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        lock (Sync) TextQueue.Enqueue(text);
    }
    internal static string[] DrainText()
    {
        lock (Sync)
        {
            if (TextQueue.Count == 0) return Array.Empty<string>();
            var result = TextQueue.ToArray();
            TextQueue.Clear();
            return result;
        }
    }
    internal static void ReleaseAll()
    {
        lock (Sync)
        {
            VirtualKeys.Clear();
            _leftPressed = false;
            _rightPressed = false;
            TextQueue.Clear();
        }
    }

    internal static KeyboardState ApplyMovement(
        KeyboardState keyboard, TouchCollection touches, int width, int height, bool isInGame)
    {
        var keys = keyboard.GetPressedKeys().ToList();
        lock (Sync) keys.AddRange(VirtualKeys);
        if (isInGame)
        {
            var screenW = TouchPanel.DisplayWidth > 0 ? TouchPanel.DisplayWidth : width;
            var screenH = TouchPanel.DisplayHeight > 0 ? TouchPanel.DisplayHeight : height;
            var center = new Vector2(screenW * .18f, screenH * .77f);
            var dead = Math.Max(10f, screenH * .05f);
            foreach (var touch in touches)
            {
                if (touch.State is not (TouchLocationState.Pressed or TouchLocationState.Moved)) continue;
                if (touch.Position.X >= screenW * .42f || touch.Position.Y <= screenH * .34f) continue;
                var delta = touch.Position - center;
                if (Math.Abs(delta.X) > dead)
                {
                    keys.Add(delta.X > 0 ? Keys.Right : Keys.Left);
                    keys.Add(delta.X > 0 ? Keys.D : Keys.A);
                }
                if (Math.Abs(delta.Y) > dead)
                {
                    keys.Add(delta.Y > 0 ? Keys.Down : Keys.Up);
                    keys.Add(delta.Y > 0 ? Keys.S : Keys.W);
                }
                break;
            }
        }
        return new KeyboardState(keys.Distinct().ToArray(), keyboard.CapsLock, keyboard.NumLock);
    }

    internal static MouseState ApplyPointer(
        MouseState mouse, TouchCollection touches, int width, int height, bool isInGame)
    {
        var screenW = TouchPanel.DisplayWidth > 0 ? TouchPanel.DisplayWidth : width;
        var screenH = TouchPanel.DisplayHeight > 0 ? TouchPanel.DisplayHeight : height;
        lock (Sync)
        {
            foreach (var touch in touches)
            {
                if (touch.State is not (TouchLocationState.Pressed or TouchLocationState.Moved)) continue;
                if (isInGame && touch.Position.X < screenW * .42f &&
                    touch.Position.Y > screenH * .34f) continue;
                _cursorX = touch.Position.X;
                _cursorY = touch.Position.Y;
                _virtualPointerReady = true;
                return new MouseState(
                    (int)_cursorX, (int)_cursorY, mouse.ScrollWheelValue,
                    ButtonState.Pressed, ButtonState.Released,
                    _rightPressed ? ButtonState.Pressed : ButtonState.Released,
                    ButtonState.Released, ButtonState.Released, mouse.HorizontalScrollWheelValue);
            }
            var x = _virtualPointerReady ? (int)_cursorX : mouse.X;
            var y = _virtualPointerReady ? (int)_cursorY : mouse.Y;
            return new MouseState(
                x, y, mouse.ScrollWheelValue,
                _leftPressed ? ButtonState.Pressed : ButtonState.Released,
                ButtonState.Released,
                _rightPressed ? ButtonState.Pressed : ButtonState.Released,
                ButtonState.Released, ButtonState.Released, mouse.HorizontalScrollWheelValue);
        }
    }
}
