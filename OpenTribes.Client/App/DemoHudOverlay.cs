namespace OpenTribes.Client.App;

using System.Globalization;
using OpenTribes.Client.Scene;
using OpenTribes.Platform.Gfx;

/// <summary>Draws the bottom demo transport bar as a cached RGBA surface and handles mouse scrubbing and VLC/CNQ3 hotkeys.</summary>
public sealed class DemoHudOverlay
{
    private readonly record struct ButtonRect(string Id, string Label, int X, int Y, int W, int H);

    private readonly List<ButtonRect> _buttons = [];
    private int _barX, _barY, _barW, _barH;
    private int _trackX, _trackY, _trackW, _trackH;
    private int _lastW, _lastH;
    private int _mouseX = -1, _mouseY = -1;
    private bool _dragging;

    // Cached 32-bit RGBA textures so the HUD renders in 1-2 draw calls instead of thousands.
    private PbmpBitmap? _barBmp;
    private string _barCacheKey = "";
    private PbmpBitmap? _tipBmp;
    private string _tipCacheKey = "";
    private int _tipX, _tipY;
    private DemoPlayback? _cachedDemo;
    private int _cachedTrackW;
    private byte[] _trackBuckets = [];
    private readonly List<(int Col, int Team)> _captureMarks = [];
    private int _totalMa, _totalBe, _totalDs, _totalOtherCap;

    /// <summary>True when the bottom HUD bar is visible.</summary>
    public bool Visible { get; set; } = true;

    /// <summary>Handles a demo transport key press.</summary>
    /// <param name="game">The active live game.</param>
    /// <param name="scancode">The SDL scancode.</param>
    /// <param name="mod">The SDL key modifier mask.</param>
    /// <param name="repeat">True when this is a key repeat event.</param>
    /// <returns>True when the demo HUD consumed the key.</returns>
    public bool HandleKey(LiveGame game, uint scancode, ushort mod, bool repeat)
    {
        if (game.Demo == null)
            return false;
        var shift = (mod & 0x0003) != 0;
        switch (scancode)
        {
            case 44: // Space
            case 14: // K
                if (repeat)
                    return true;
                game.ToggleDemoPause();
                return true;
            case 80: // Left
                game.SeekDemo(game.Demo.ClockMs - (shift ? 30000 : 5000));
                return true;
            case 79: // Right
                game.SeekDemo(game.Demo.ClockMs + (shift ? 30000 : 5000));
                return true;
            case 54: // Comma
                game.StepDemoFrame(-1);
                return true;
            case 55: // Period
                game.StepDemoFrame(1);
                return true;
            case 45: // Minus
            case 47: // Left bracket
                if (repeat)
                    return true;
                game.ChangeDemoSpeed(-1);
                return true;
            case 46: // Equals
            case 48: // Right bracket
                if (repeat)
                    return true;
                game.ChangeDemoSpeed(1);
                return true;
            case 30: // 1
            case 42: // Backspace
                if (repeat)
                    return true;
                game.ResetDemoSpeed();
                return true;
            case 5:  // B
            case 19: // P
            case 75: // PageUp
                if (repeat)
                    return true;
                game.JumpDemoEvent(-1, shift ? 0 : 3000);
                return true;
            case 17: // N
            case 78: // PageDown
                if (repeat)
                    return true;
                game.JumpDemoEvent(1, shift ? 0 : 3000);
                return true;
            case 74: // Home
                if (repeat)
                    return true;
                game.SeekDemo(game.Demo.StartMs);
                return true;
            case 77: // End
                if (repeat)
                    return true;
                game.SeekDemo(Math.Max(game.Demo.StartMs, game.Demo.DurationMs - 1000));
                return true;
            case 11: // H
                if (repeat)
                    return true;
                Visible = !Visible;
                _dragging = false;
                return true;
            case 16: // M
                if (repeat)
                    return true;
                game.ToggleDemoMute();
                return true;
            default:
                return false;
        }
    }

    /// <summary>Handles mouse motion over the demo window.</summary>
    /// <param name="game">The active live game.</param>
    /// <param name="px">The cursor x coordinate in surface pixels.</param>
    /// <param name="py">The cursor y coordinate in surface pixels.</param>
    /// <returns>True when the demo HUD consumed the motion.</returns>
    public bool HandleMouseMotion(LiveGame game, int px, int py)
    {
        _mouseX = px;
        _mouseY = py;
        if (!Visible || game.Demo == null)
            return false;
        if (_dragging)
        {
            ScrubTo(game, px);
            return true;
        }
        return InsideBar(px, py);
    }

    /// <summary>Handles a mouse button event over the demo window.</summary>
    /// <param name="game">The active live game.</param>
    /// <param name="button">The button index (0 for left).</param>
    /// <param name="down">True for press, false for release.</param>
    /// <param name="px">The cursor x coordinate in surface pixels.</param>
    /// <param name="py">The cursor y coordinate in surface pixels.</param>
    /// <returns>True when the demo HUD consumed the event.</returns>
    public bool HandleMouseButton(LiveGame game, int button, bool down, int px, int py)
    {
        _mouseX = px;
        _mouseY = py;
        if (game.Demo == null)
            return false;
        if (button != 0)
            return Visible && InsideBar(px, py);
        if (!down)
        {
            if (!_dragging)
                return Visible && InsideBar(px, py);
            _dragging = false;
            return true;
        }
        if (!Visible)
            return false;
        if (_lastW > 0 && _lastH > 0)
            ComputeLayout(_lastW, _lastH, game.Demo);
        if (InsideTrack(px, py))
        {
            _dragging = true;
            ScrubTo(game, px);
            return true;
        }
        foreach (var b in _buttons)
        {
            if (px >= b.X && px <= b.X + b.W && py >= b.Y && py <= b.Y + b.H)
            {
                InvokeButton(game, b.Id);
                return true;
            }
        }
        return InsideBar(px, py);
    }

    /// <summary>Draws the bottom demo transport bar and event markers in 1-2 cached texture blits.</summary>
    /// <param name="dev">The graphics device.</param>
    /// <param name="game">The active live game.</param>
    public void Render(IGfxDevice dev, LiveGame? game)
    {
        if (game?.Demo == null || !game.ViewerMode)
            return;
        var demo = game.Demo;
        _lastW = dev.Width;
        _lastH = dev.Height;
        var scale = dev.Width >= 1100 ? 2 : 1;

        if (!Visible)
            return;
        ComputeLayout(dev.Width, dev.Height, demo);
        EnsureTrackBuckets(demo);

        var hoveredId = "";
        foreach (var btn in _buttons)
        {
            if (_mouseX >= btn.X && _mouseX <= btn.X + btn.W && _mouseY >= btn.Y && _mouseY <= btn.Y + btn.H)
            {
                hoveredId = btn.Id;
                break;
            }
        }

        var frac = demo.DurationMs > 0 ? Math.Clamp(demo.ClockMs / demo.DurationMs, 0, 1) : 0;
        var fillW = (int)Math.Round(_trackW * frac);
        var tenths = (long)Math.Floor(Math.Max(0, demo.ClockMs) / 100.0);
        var (maNow, beNow, dsNow, otherCapNow, kNow, dNow) = CountEventsUpTo(demo, demo.ClockMs);
        var barKey = string.Create(CultureInfo.InvariantCulture,
            $"{_barW}x{_barH}|{scale}|{tenths}|{fillW}|{(demo.Paused ? 1 : 0)}|{(game.IsDemoMuted ? 1 : 0)}|{demo.Speed:0.##}|{hoveredId}|{game.ActiveDemoEventText}|{game.DemoName}|{maNow},{beNow},{dsNow},{otherCapNow},{kNow},{dNow}");

        if (_barBmp == null || _barBmp.Width != _barW || _barBmp.Height != _barH || _barCacheKey != barKey)
        {
            RasterizeBar(dev, game, demo, scale, fillW, hoveredId, maNow, beNow, dsNow, otherCapNow, kNow, dNow);
            _barCacheKey = barKey;
        }
        if (_barBmp != null)
            dev.Blit(_barBmp, _barX, _barY);

        // Hover tooltip above the scrubber track.
        if (_dragging || InsideTrack(_mouseX, _mouseY))
        {
            var hf = _trackW > 0 ? Math.Clamp((_mouseX - _trackX) / (double)_trackW, 0, 1) : 0;
            var hoverMs = hf * demo.DurationMs;
            var tip = FormatClock(hoverMs);
            var near = FindNearestEvent(demo, hoverMs, Math.Max(1500, demo.DurationMs * 0.015));
            if (near != null)
            {
                var tag = near.Kind == DemoEventKind.Capture
                    ? (near.Team == 0 ? "BE CAP" : near.Team == 1 ? "DS CAP" : "CAP")
                    : near.Kind.ToString().ToUpperInvariant();
                tip += " | " + tag + ": " + near.Text;
            }
            var maxTip = Math.Max(16, (_barW / (6 * scale)) - 4);
            if (tip.Length > maxTip)
                tip = tip[..(maxTip - 2)] + "..";
            var tw = Measure(tip, scale) + (8 * scale);
            var th = (7 * scale) + (6 * scale);
            var tx = Math.Clamp(_mouseX - (tw / 2), _barX, _barX + _barW - tw);
            var ty = _barY - th - (4 * scale);
            if (ty >= 2 && tw > 0 && th > 0)
            {
                _tipX = tx;
                _tipY = ty;
                var tipKey = $"{tw}x{th}|{scale}|{tip}";
                if (_tipBmp == null || _tipBmp.Width != tw || _tipBmp.Height != th || _tipCacheKey != tipKey)
                {
                    RasterizeTooltip(dev, tw, th, scale, tip);
                    _tipCacheKey = tipKey;
                }
                if (_tipBmp != null)
                    dev.Blit(_tipBmp, _tipX, _tipY);
            }
        }
    }

    private static (int Ma, int Be, int Ds, int OtherCap, int Kill, int Death) CountEventsUpTo(DemoPlayback demo, double clockMs)
    {
        int ma = 0, be = 0, ds = 0, other = 0, kill = 0, death = 0;
        foreach (var ev in demo.Events)
        {
            if (ev.TimeMs > clockMs)
                break;
            switch (ev.Kind)
            {
                case DemoEventKind.Midair:
                    ++ma;
                    break;
                case DemoEventKind.Capture:
                    if (ev.Team == 0)
                        ++be;
                    else if (ev.Team == 1)
                        ++ds;
                    else
                        ++other;
                    break;
                case DemoEventKind.Kill:
                    ++kill;
                    break;
                case DemoEventKind.Death:
                    ++death;
                    break;
                default:
                    break;
            }
        }
        return (ma, be, ds, other, kill, death);
    }

    private void EnsureTrackBuckets(DemoPlayback demo)
    {
        if (ReferenceEquals(_cachedDemo, demo) && _cachedTrackW == _trackW)
            return;
        _cachedDemo = demo;
        _cachedTrackW = _trackW;
        _trackBuckets = new byte[Math.Max(1, _trackW)];
        _captureMarks.Clear();
        _totalMa = _totalBe = _totalDs = _totalOtherCap = 0;

        foreach (var ev in demo.Events)
        {
            byte prio = 0;
            switch (ev.Kind)
            {
                case DemoEventKind.Midair:
                    ++_totalMa;
                    prio = 3;
                    break;
                case DemoEventKind.Capture:
                    if (ev.Team == 0)
                        ++_totalBe;
                    else if (ev.Team == 1)
                        ++_totalDs;
                    else
                        ++_totalOtherCap;
                    if (demo.DurationMs > 0 && _trackW > 0)
                    {
                        var cf = Math.Clamp(ev.TimeMs / demo.DurationMs, 0, 1);
                        var ccol = Math.Clamp((int)Math.Round((_trackW - 1) * cf), 0, _trackW - 1);
                        _captureMarks.Add((ccol, ev.Team));
                    }
                    continue;
                case DemoEventKind.Kill:
                    prio = 2;
                    break;
                case DemoEventKind.Death:
                    prio = 1;
                    break;
                default:
                    break;
            }
            if (demo.DurationMs > 0 && _trackW > 0)
            {
                var ef = Math.Clamp(ev.TimeMs / demo.DurationMs, 0, 1);
                var col = Math.Clamp((int)Math.Round((_trackW - 1) * ef), 0, _trackW - 1);
                if (prio > _trackBuckets[col])
                    _trackBuckets[col] = prio;
            }
        }
    }

    private void RasterizeBar(IGfxDevice dev, LiveGame game, DemoPlayback demo, int scale, int fillW, string hoveredId,
        int maNow, int beNow, int dsNow, int otherCapNow, int kNow, int dNow)
    {
        if (_barBmp == null || _barBmp.Width != _barW || _barBmp.Height != _barH)
        {
            if (_barBmp != null)
                dev.FlushTexture(_barBmp);
            _barBmp = new PbmpBitmap
            {
                Width = _barW,
                Height = _barH,
                Depth = 32,
                Attributes = BitmapAttributes.Transparent | BitmapAttributes.OwnsMemory,
                Pixels = new byte[_barW * _barH * 4],
            };
        }
        var px = _barBmp.Pixels;
        int w = _barW, h = _barH;

        // Panel background and top accent line.
        FillBox(px, w, h, 0, 0, w, h, 14, 19, 22, 224);
        FillBox(px, w, h, 0, 0, w, 2, 76, 128, 114, 232);

        var pad = 8 * scale;
        var y1 = 5 * scale;
        var x = pad;

        // Status badge (PLAY / PAUSED).
        var state = demo.Paused ? "PAUSED" : "PLAY";
        var badgeW = Measure(state, scale) + (8 * scale);
        var badgeH = (7 * scale) + (4 * scale);
        if (demo.Paused)
            FillBox(px, w, h, x, y1 - scale, badgeW, badgeH, 204, 134, 34, 244);
        else
            FillBox(px, w, h, x, y1 - scale, badgeW, badgeH, 40, 152, 108, 244);
        DrawTextBuf(px, w, h, x + (4 * scale), y1 + scale, state, scale, 10, 14, 16);
        x += badgeW + (6 * scale);

        if (game.IsDemoMuted)
        {
            const string muteLabel = "MUTE";
            var mw = Measure(muteLabel, scale) + (6 * scale);
            FillBox(px, w, h, x, y1 - scale, mw, badgeH, 186, 56, 56, 244);
            DrawTextBuf(px, w, h, x + (3 * scale), y1 + scale, muteLabel, scale, 250, 244, 244);
            x += mw + (6 * scale);
        }

        // Speed badge.
        var speedText = demo.Speed.ToString("0.##", CultureInfo.InvariantCulture) + "X";
        var spdW = Measure(speedText, scale) + (8 * scale);
        var nonUnity = Math.Abs(demo.Speed - 1.0) > 0.001;
        FillBox(px, w, h, x, y1 - scale, spdW, badgeH,
            nonUnity ? (byte)190 : (byte)45, nonUnity ? (byte)160 : (byte)70, nonUnity ? (byte)45 : (byte)82, 244);
        DrawTextBuf(px, w, h, x + (4 * scale), y1 + scale, speedText, scale,
            nonUnity ? (byte)16 : (byte)228, nonUnity ? (byte)16 : (byte)242, nonUnity ? (byte)16 : (byte)238);
        x += spdW + (8 * scale);

        // Clock: MM:SS.d / MM:SS.d.
        var clockText = FormatClock(demo.ClockMs) + " / " + FormatClock(demo.DurationMs);
        DrawTextBuf(px, w, h, x, y1 + scale, clockText, scale, 178, 238, 214);
        x += Measure(clockText, scale) + (10 * scale);

        // Demo name or active event callout.
        var headerRight = game.ActiveDemoEventText.Length > 0 ? game.ActiveDemoEventText : game.DemoName;
        var maxHeaderChars = Math.Max(0, (w - pad - x) / (6 * scale));
        if (maxHeaderChars > 4 && headerRight.Length > 0)
        {
            if (headerRight.Length > maxHeaderChars)
                headerRight = headerRight[..(maxHeaderChars - 2)] + "..";
            var hasEvent = game.ActiveDemoEventText.Length > 0;
            DrawTextBuf(px, w, h, x, y1 + scale, headerRight, scale,
                hasEvent ? (byte)255 : (byte)184, hasEvent ? (byte)222 : (byte)204, hasEvent ? (byte)112 : (byte)198);
        }

        // Timeline track.
        var tx = _trackX - _barX;
        var ty = _trackY - _barY;
        FillBox(px, w, h, tx, ty, _trackW, _trackH, 36, 48, 54, 244);
        if (fillW > 0)
            FillBox(px, w, h, tx, ty, fillW, _trackH, 84, 176, 146, 236);

        // Deduplicated combat event ticks along the timeline track.
        var tickW = Math.Max(2, scale);
        for (var col = 0; col < _trackBuckets.Length; ++col)
        {
            var prio = _trackBuckets[col];
            if (prio == 0)
                continue;
            (var r, var g, var b, var topPad) = prio switch
            {
                3 => ((byte)255, (byte)220, (byte)64, -2 * scale),
                2 => ((byte)96, (byte)224, (byte)132, 0),
                _ => ((byte)204, (byte)112, (byte)132, 3 * scale),
            };
            FillBox(px, w, h, tx + col, ty + topPad, tickW, _trackH - topPad, r, g, b, 244);
        }

        // Flag capture markers drawn on top, color-coded by scoring team (BE orange-red vs DS cyan).
        var capW = Math.Max(3, scale + 1);
        foreach (var (col, team) in _captureMarks)
        {
            (var r, var g, var b) = team switch
            {
                0 => ((byte)255, (byte)86, (byte)56),   // Blood Eagle (BE)
                1 => ((byte)56, (byte)224, (byte)255),  // Diamond Sword (DS)
                _ => ((byte)196, (byte)124, (byte)255), // Other team
            };
            var cx = tx + Math.Clamp(col - (capW / 2), 0, Math.Max(0, _trackW - capW));
            FillBox(px, w, h, cx, ty - (3 * scale), capW, _trackH + (3 * scale), r, g, b, 255);
            FillBox(px, w, h, cx, ty - (3 * scale), capW, scale, 255, 255, 255, 240);
        }

        // Playhead knob.
        var knobX = tx + fillW;
        var knobHalf = 2 * scale;
        FillBox(px, w, h, knobX - knobHalf, ty - (2 * scale), (knobHalf * 2) + 1, _trackH + (4 * scale), 244, 250, 248, 255);

        // Transport buttons.
        foreach (var btn in _buttons)
        {
            var hover = btn.Id == hoveredId;
            var bx = btn.X - _barX;
            var by = btn.Y - _barY;
            FillBox(px, w, h, bx, by, btn.W, btn.H,
                hover ? (byte)58 : (byte)34, hover ? (byte)86 : (byte)46, hover ? (byte)78 : (byte)52, 244);
            var ltx = bx + ((btn.W - Measure(btn.Label, scale)) / 2);
            var lty = by + ((btn.H - (7 * scale)) / 2);
            DrawTextBuf(px, w, h, ltx, lty, btn.Label, scale,
                hover ? (byte)255 : (byte)216, hover ? (byte)255 : (byte)230, hover ? (byte)255 : (byte)226);
        }

        // Live running counts up to the current playback clock on the right of the button row.
        if (_buttons.Count > 0)
        {
            var rightStart = (_buttons[^1].X - _barX) + _buttons[^1].W + (8 * scale);
            var sy = (_buttons[0].Y - _barY) + ((_buttons[0].H - (7 * scale)) / 2);
            var segments = new List<(string Text, byte R, byte G, byte B)>();
            if (_totalBe > 0 || _totalDs > 0)
            {
                segments.Add(($"BE:{beNow}", 255, 108, 76));
                segments.Add(($" DS:{dsNow}", 76, 228, 255));
            }
            else if (_totalOtherCap > 0)
            {
                segments.Add(($"CAP:{otherCapNow}", 196, 148, 255));
            }
            if (_totalMa > 0)
                segments.Add(($" MA:{maNow}", 255, 220, 84));
            segments.Add(($" K:{kNow} D:{dNow}  [H:HIDE]", 176, 202, 196));

            var totalW = 0;
            foreach (var (text, r, g, b) in segments)
                totalW += Measure(text, scale);
            var sx = w - pad - totalW;
            if (sx > rightStart)
            {
                foreach (var (text, r, g, b) in segments)
                {
                    DrawTextBuf(px, w, h, sx, sy, text, scale, r, g, b);
                    sx += Measure(text, scale);
                }
            }
        }

        dev.FlushTexture(_barBmp);
    }

    private void RasterizeTooltip(IGfxDevice dev, int tw, int th, int scale, string tip)
    {
        if (_tipBmp == null || _tipBmp.Width != tw || _tipBmp.Height != th)
        {
            if (_tipBmp != null)
                dev.FlushTexture(_tipBmp);
            _tipBmp = new PbmpBitmap
            {
                Width = tw,
                Height = th,
                Depth = 32,
                Attributes = BitmapAttributes.Transparent | BitmapAttributes.OwnsMemory,
                Pixels = new byte[tw * th * 4],
            };
        }
        var px = _tipBmp.Pixels;
        FillBox(px, tw, th, 0, 0, tw, th, 16, 22, 26, 236);
        FillBox(px, tw, th, 0, th - 2, tw, 2, 96, 176, 148, 232);
        DrawTextBuf(px, tw, th, 4 * scale, 3 * scale, tip, scale, 232, 244, 240);
        dev.FlushTexture(_tipBmp);
    }

    private static void FillBox(byte[] px, int w, int h, int x, int y, int bw, int bh, byte r, byte g, byte b, byte a)
    {
        var x0 = Math.Max(0, x);
        var y0 = Math.Max(0, y);
        var x1 = Math.Min(w, x + bw);
        var y1 = Math.Min(h, y + bh);
        if (x0 >= x1 || y0 >= y1)
            return;
        for (var row = y0; row < y1; ++row)
        {
            var off = ((row * w) + x0) * 4;
            for (var col = x0; col < x1; ++col)
            {
                px[off] = r;
                px[off + 1] = g;
                px[off + 2] = b;
                px[off + 3] = a;
                off += 4;
            }
        }
    }

    private static void DrawTextBuf(byte[] px, int w, int h, int x, int y, string text, int scale, byte r, byte g, byte b)
    {
        var cx = x;
        foreach (var raw in text)
        {
            var c = char.ToUpperInvariant(raw);
            if (Glyphs.TryGetValue(c, out var rows))
            {
                for (var row = 0; row < 7; ++row)
                {
                    var bits = rows[row];
                    for (var col = 0; col < 5; ++col)
                    {
                        if ((bits & (1 << (4 - col))) != 0)
                            FillBox(px, w, h, cx + (col * scale), y + (row * scale), scale, scale, r, g, b, 255);
                    }
                }
            }
            cx += 6 * scale;
        }
    }

    private void ComputeLayout(int w, int h, DemoPlayback demo)
    {
        var scale = w >= 1100 ? 2 : 1;
        var marginX = 10 * scale;
        var marginBottom = 8 * scale;
        _barW = Math.Max(200, w - (marginX * 2));
        _barH = 54 * scale;
        _barX = marginX;
        _barY = Math.Max(0, h - _barH - marginBottom);

        var pad = 8 * scale;
        _trackX = _barX + pad;
        _trackY = _barY + (21 * scale);
        _trackW = Math.Max(40, _barW - (pad * 2));
        _trackH = 9 * scale;

        _buttons.Clear();
        var by = _barY + (35 * scale);
        var bh = 14 * scale;
        var bx = _barX + pad;
        var gap = 4 * scale;
        (string Id, string Label)[] specs =
        [
            ("start", "|<"),
            ("back", "-5S"),
            ("play", demo.Paused ? "PLAY" : "PAUSE"),
            ("fwd", "+5S"),
            ("end", ">|"),
            ("prevEv", "<EV"),
            ("nextEv", "EV>"),
            ("slow", "SPD-"),
            ("norm", "1X"),
            ("fast", "SPD+"),
        ];
        foreach (var (id, label) in specs)
        {
            var bw = Measure(label, scale) + (8 * scale);
            if (bx + bw > _barX + _barW - pad)
                break;
            _buttons.Add(new(id, label, bx, by, bw, bh));
            bx += bw + gap;
        }
    }

    private static void InvokeButton(LiveGame game, string id)
    {
        if (game.Demo == null)
            return;
        switch (id)
        {
            case "start":
                game.SeekDemo(game.Demo.StartMs);
                break;
            case "back":
                game.SeekDemo(game.Demo.ClockMs - 5000);
                break;
            case "play":
                game.ToggleDemoPause();
                break;
            case "fwd":
                game.SeekDemo(game.Demo.ClockMs + 5000);
                break;
            case "end":
                game.SeekDemo(Math.Max(game.Demo.StartMs, game.Demo.DurationMs - 1000));
                break;
            case "prevEv":
                game.JumpDemoEvent(-1);
                break;
            case "nextEv":
                game.JumpDemoEvent(1);
                break;
            case "slow":
                game.ChangeDemoSpeed(-1);
                break;
            case "norm":
                game.ResetDemoSpeed();
                break;
            case "fast":
                game.ChangeDemoSpeed(1);
                break;
            default:
                break;
        }
    }

    private void ScrubTo(LiveGame game, int px)
    {
        if (game.Demo == null || _trackW <= 0)
            return;
        var f = Math.Clamp((px - _trackX) / (double)_trackW, 0, 1);
        game.SeekDemo(f * game.Demo.DurationMs);
    }

    private bool InsideBar(int x, int y) => x >= _barX && x <= _barX + _barW && y >= _barY && y <= _barY + _barH;
    private bool InsideTrack(int x, int y) => x >= _trackX - 4 && x <= _trackX + _trackW + 4 && y >= _trackY - 5 && y <= _trackY + _trackH + 5;

    private static DemoEventMark? FindNearestEvent(DemoPlayback demo, double ms, double maxDist)
    {
        DemoEventMark? best = null;
        var bestDist = maxDist;
        foreach (var e in demo.Events)
        {
            var d = Math.Abs(e.TimeMs - ms);
            if (d < bestDist)
            {
                bestDist = d;
                best = e;
            }
        }
        return best;
    }

    private static string FormatClock(double ms)
    {
        var sec = Math.Max(0, ms / 1000.0);
        var mins = (int)(sec / 60);
        var rem = sec - (mins * 60);
        return mins.ToString("00", CultureInfo.InvariantCulture) + ":" + rem.ToString("00.0", CultureInfo.InvariantCulture);
    }

    private static int Measure(string text, int scale) => text.Length * 6 * scale;

    // Compact 5x7 uppercase ASCII font for palette-independent HUD rendering.
    private static readonly Dictionary<char, byte[]> Glyphs = new()
    {
        ['0'] = [0x0E, 0x11, 0x13, 0x15, 0x19, 0x11, 0x0E],
        ['1'] = [0x04, 0x0C, 0x04, 0x04, 0x04, 0x04, 0x0E],
        ['2'] = [0x0E, 0x11, 0x01, 0x02, 0x04, 0x08, 0x1F],
        ['3'] = [0x1F, 0x02, 0x04, 0x02, 0x01, 0x11, 0x0E],
        ['4'] = [0x02, 0x06, 0x0A, 0x12, 0x1F, 0x02, 0x02],
        ['5'] = [0x1F, 0x10, 0x1E, 0x01, 0x01, 0x11, 0x0E],
        ['6'] = [0x06, 0x08, 0x10, 0x1E, 0x11, 0x11, 0x0E],
        ['7'] = [0x1F, 0x01, 0x02, 0x04, 0x08, 0x08, 0x08],
        ['8'] = [0x0E, 0x11, 0x11, 0x0E, 0x11, 0x11, 0x0E],
        ['9'] = [0x0E, 0x11, 0x11, 0x0F, 0x01, 0x02, 0x0C],
        ['A'] = [0x0E, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11],
        ['B'] = [0x1E, 0x11, 0x11, 0x1E, 0x11, 0x11, 0x1E],
        ['C'] = [0x0E, 0x11, 0x10, 0x10, 0x10, 0x11, 0x0E],
        ['D'] = [0x1C, 0x12, 0x11, 0x11, 0x11, 0x12, 0x1C],
        ['E'] = [0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x1F],
        ['F'] = [0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x10],
        ['G'] = [0x0E, 0x11, 0x10, 0x17, 0x11, 0x11, 0x0F],
        ['H'] = [0x11, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11],
        ['I'] = [0x0E, 0x04, 0x04, 0x04, 0x04, 0x04, 0x0E],
        ['J'] = [0x07, 0x02, 0x02, 0x02, 0x02, 0x12, 0x0C],
        ['K'] = [0x11, 0x12, 0x14, 0x18, 0x14, 0x12, 0x11],
        ['L'] = [0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x1F],
        ['M'] = [0x11, 0x1B, 0x15, 0x15, 0x11, 0x11, 0x11],
        ['N'] = [0x11, 0x19, 0x15, 0x13, 0x11, 0x11, 0x11],
        ['O'] = [0x0E, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E],
        ['P'] = [0x1E, 0x11, 0x11, 0x1E, 0x10, 0x10, 0x10],
        ['Q'] = [0x0E, 0x11, 0x11, 0x11, 0x15, 0x12, 0x0D],
        ['R'] = [0x1E, 0x11, 0x11, 0x1E, 0x14, 0x12, 0x11],
        ['S'] = [0x0F, 0x10, 0x10, 0x0E, 0x01, 0x01, 0x1E],
        ['T'] = [0x1F, 0x04, 0x04, 0x04, 0x04, 0x04, 0x04],
        ['U'] = [0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E],
        ['V'] = [0x11, 0x11, 0x11, 0x11, 0x11, 0x0A, 0x04],
        ['W'] = [0x11, 0x11, 0x11, 0x15, 0x15, 0x1B, 0x11],
        ['X'] = [0x11, 0x11, 0x0A, 0x04, 0x0A, 0x11, 0x11],
        ['Y'] = [0x11, 0x11, 0x0A, 0x04, 0x04, 0x04, 0x04],
        ['Z'] = [0x1F, 0x01, 0x02, 0x04, 0x08, 0x10, 0x1F],
        [':'] = [0x00, 0x04, 0x04, 0x00, 0x04, 0x04, 0x00],
        ['.'] = [0x00, 0x00, 0x00, 0x00, 0x00, 0x0C, 0x0C],
        [','] = [0x00, 0x00, 0x00, 0x00, 0x04, 0x04, 0x08],
        ['/'] = [0x01, 0x01, 0x02, 0x04, 0x08, 0x10, 0x10],
        ['-'] = [0x00, 0x00, 0x00, 0x1F, 0x00, 0x00, 0x00],
        ['+'] = [0x00, 0x04, 0x04, 0x1F, 0x04, 0x04, 0x00],
        ['<'] = [0x02, 0x04, 0x08, 0x10, 0x08, 0x04, 0x02],
        ['>'] = [0x08, 0x04, 0x02, 0x01, 0x02, 0x04, 0x08],
        ['|'] = [0x04, 0x04, 0x04, 0x04, 0x04, 0x04, 0x04],
        ['['] = [0x0E, 0x08, 0x08, 0x08, 0x08, 0x08, 0x0E],
        [']'] = [0x0E, 0x02, 0x02, 0x02, 0x02, 0x02, 0x0E],
        ['('] = [0x02, 0x04, 0x08, 0x08, 0x08, 0x04, 0x02],
        [')'] = [0x08, 0x04, 0x02, 0x02, 0x02, 0x04, 0x08],
        ['!'] = [0x04, 0x04, 0x04, 0x04, 0x04, 0x00, 0x04],
        ['?'] = [0x0E, 0x11, 0x01, 0x06, 0x04, 0x00, 0x04],
        ['_'] = [0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x1F],
        ['\''] = [0x04, 0x04, 0x08, 0x00, 0x00, 0x00, 0x00],
    };
}
