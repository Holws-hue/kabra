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
    private static readonly HashSet<Keys> TapKeys = new();
    private static float _analogX, _analogY;
    private static bool _mapKeyWasDown;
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
    internal static void SetAnalogDirection(float x, float y)
    {
        lock (Sync)
        {
            _analogX = Math.Clamp(x, -1f, 1f);
            _analogY = Math.Clamp(y, -1f, 1f);
        }
    }

    internal static void TapVirtualKey(Keys key)
    {
        lock (Sync) TapKeys.Add(key);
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
            TapKeys.Clear();
            _analogX = _analogY = 0f;
            _mapKeyWasDown = false;
            _leftPressed = false;
            _rightPressed = false;
            TextQueue.Clear();
        }
    }

    internal static KeyboardState ApplyMovement(
        KeyboardState keyboard, TouchCollection touches, int width, int height, bool isInGame)
    {
        var keys = keyboard.GetPressedKeys().ToList();
        lock (Sync)
        {
            keys.AddRange(VirtualKeys);
            keys.AddRange(TapKeys);
            TapKeys.Clear();
            // Continuous eight-direction input from Android thumbstick.
            const float threshold = .26f;
            if (_analogX < -threshold) { keys.Add(Keys.Left); keys.Add(Keys.A); }
            else if (_analogX > threshold) { keys.Add(Keys.Right); keys.Add(Keys.D); }
            if (_analogY < -threshold) { keys.Add(Keys.Up); keys.Add(Keys.W); }
            else if (_analogY > threshold) { keys.Add(Keys.Down); keys.Add(Keys.S); }
        }
        // Honor the original PC's M shortcut on a hardware keyboard too.
        var mapPressed = isInGame && keys.Contains(Keys.M);
        if (mapPressed && !_mapKeyWasDown)
            Intersect.Client.Core.AndroidBridge.KabraMapKeyPressed();
        _mapKeyWasDown = mapPressed;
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
