using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using ImGuiNET;
using ModularServerRack.UI;
using UnityEngine;

namespace ModularServerRack.UiPreview
{
    /// <summary>
    /// Zero-NuGet native Win32 + OpenGL 1.1 desktop host for Stationeers' exact RG.ImGui / cimgui.dll.
    /// Supports both live interactive UI iteration (full mouse, wheel, keyboard, UTF-16 text input, resize)
    /// and deterministic headless-style framebuffer PNG capture for automated visual inspection.
    /// </summary>
    internal sealed class NativeGlWindow : IDisposable
    {
        private IntPtr _hwnd;
        private IntPtr _hdc;
        private IntPtr _hglrc;
        private IntPtr _imguiCtx;
        private uint _fontTextureId;
        private GCHandle _glyphRangesPin;
        private bool _glyphRangesPinned;
        private WndProcDelegate _wndProcKeepAlive;
        private bool _closing;
        private bool _disposed;
        private string _className;

        public const float StationeersBaseFontSizePx = 24f;

        public int Width { get; private set; }
        public int Height { get; private set; }
        public float BaseFontSizePx { get; }
        public string LoadedRegularFontName { get; private set; } = "Default";
        public bool IsClosing => _closing;

        public NativeGlWindow(string title, int width, int height, bool visible, float fontSizePx = StationeersBaseFontSizePx)
        {
            SetProcessDPIAware();
            Width = Math.Max(640, width);
            Height = Math.Max(420, height);
            BaseFontSizePx = fontSizePx >= 10f && fontSizePx <= 48f ? fontSizePx : StationeersBaseFontSizePx;
            _className = "MsrUiPreviewWnd_" + Guid.NewGuid().ToString("N");
            _wndProcKeepAlive = WndProc;

            IntPtr hInstance = GetModuleHandle(null);
            var wc = new WNDCLASSEX
            {
                cbSize = (uint)Marshal.SizeOf(typeof(WNDCLASSEX)),
                style = CS_OWNDC | CS_HREDRAW | CS_VREDRAW,
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProcKeepAlive),
                hInstance = hInstance,
                hCursor = LoadCursor(IntPtr.Zero, (IntPtr)IDC_ARROW),
                lpszClassName = _className
            };
            if (RegisterClassEx(ref wc) == 0)
                throw new InvalidOperationException($"RegisterClassEx failed (err={Marshal.GetLastWin32Error()}).");

            // Use borderless WS_POPUP when hidden (--capture) so 1440p/4K captures aren't clipped to the desktop work area.
            uint style = visible ? (WS_OVERLAPPEDWINDOW | WS_VISIBLE) : WS_POPUP;
            var rc = new RECT { Left = 0, Top = 0, Right = Width, Bottom = Height };
            AdjustWindowRectEx(ref rc, style, false, 0);
            int winW = rc.Right - rc.Left;
            int winH = rc.Bottom - rc.Top;

            _hwnd = CreateWindowEx(
                0, _className, title, style,
                visible ? CW_USEDEFAULT : 0, visible ? CW_USEDEFAULT : 0, winW, winH,
                IntPtr.Zero, IntPtr.Zero, hInstance, IntPtr.Zero);
            if (_hwnd == IntPtr.Zero)
                throw new InvalidOperationException($"CreateWindowEx failed (err={Marshal.GetLastWin32Error()}).");

            _hdc = GetDC(_hwnd);
            var pfd = new PIXELFORMATDESCRIPTOR
            {
                nSize = (ushort)Marshal.SizeOf(typeof(PIXELFORMATDESCRIPTOR)),
                nVersion = 1,
                dwFlags = PFD_DRAW_TO_WINDOW | PFD_SUPPORT_OPENGL | PFD_DOUBLEBUFFER,
                iPixelType = PFD_TYPE_RGBA,
                cColorBits = 32,
                cAlphaBits = 8,
                cDepthBits = 0,
                iLayerType = PFD_MAIN_PLANE
            };
            int pf = ChoosePixelFormat(_hdc, ref pfd);
            if (pf == 0 || !SetPixelFormat(_hdc, pf, ref pfd))
                throw new InvalidOperationException($"SetPixelFormat failed (err={Marshal.GetLastWin32Error()}).");

            _hglrc = wglCreateContext(_hdc);
            if (_hglrc == IntPtr.Zero || !wglMakeCurrent(_hdc, _hglrc))
                throw new InvalidOperationException($"wglCreateContext/wglMakeCurrent failed (err={Marshal.GetLastWin32Error()}).");

            InitImGui();
            if (visible)
            {
                ShowWindow(_hwnd, SW_SHOW);
                UpdateWindow(_hwnd);
            }
        }

        private unsafe void InitImGui()
        {
            _imguiCtx = ImGui.CreateContext();
            ImGuiIOPtr io = ImGui.GetIO();
            io.IniFilename = null;
            io.ConfigFlags |= ImGuiConfigFlags.NavEnableKeyboard;
            io.DisplaySize = new Vector2(Width, Height);
            io.DisplayFramebufferScale = new Vector2(1f, 1f);
            io.DeltaTime = 1f / 60f;
            // Match Stationeers Base.unity ImGuiManager config
            io.FontGlobalScale = 1f;
            io.FontAllowUserScaling = false;

            // Mirror Stationeers' DefaultStyle.asset baseline, then run the exact same runtime fixups
            // that MsrImGuiFontAtlasPatch applies in live Stationeers before ImGui.NewFrame().
            ImGuiStylePtr style = ImGui.GetStyle();
            ApplyStationeersDefaultStyle(style);
            MsrImGuiFonts.ApplyInGameStyleFixups(style);

            // Extended glyph ranges so em-dash (—), en-dash (–), middle dot (·), degree (°),
            // arrows (→), smart quotes (’), and math glyphs (>=, <=) render crisp instead of '?'.
            ushort[] glyphRanges =
            {
                0x0020, 0x00FF, // Basic Latin + Latin-1 Supplement (·, °, ×, ±)
                0x2010, 0x2027, // General Punctuation (–, —, ‘, ’, “, ”, •, …)
                0x2190, 0x21FF, // Arrows (←, ↑, →, ↓, ↔)
                0x2200, 0x22FF, // Mathematical Operators (≤, ≥, ≈, ≠, ∞)
                0
            };

            // Match Stationeers' real StreamingAssets/Fonts/RobotoMono TTFs when available,
            // falling back cleanly to Windows monospace fonts (Consolas / Cascadia Mono).
            string stationeersDir = ResolveStationeersDirMetadata();
            string saFontsDir = !string.IsNullOrEmpty(stationeersDir)
                ? Path.Combine(stationeersDir, "rocketstation_Data", "StreamingAssets", "Fonts")
                : null;
            string winFontsDir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);

            string[] regularCandidates =
            {
                saFontsDir != null ? Path.Combine(saFontsDir, "RobotoMono-Regular.ttf") : null,
                Path.Combine(winFontsDir, "consola.ttf"),
                Path.Combine(winFontsDir, "CascadiaMono.ttf"),
                Path.Combine(winFontsDir, "lucon.ttf")
            };
            string[] boldCandidates =
            {
                saFontsDir != null ? Path.Combine(saFontsDir, "RobotoMono-Bold.ttf") : null,
                Path.Combine(winFontsDir, "consolab.ttf"),
                Path.Combine(winFontsDir, "CascadiaMono.ttf"),
                Path.Combine(winFontsDir, "consola.ttf")
            };

            _glyphRangesPin = GCHandle.Alloc(glyphRanges, GCHandleType.Pinned);
            _glyphRangesPinned = true;

            // Match Stationeers ProggyFont.asset font[0]: SizeInPixels=24, Oversample=(3,1), PixelSnapH=false, RasterizerMultiply=1
            string loadedRegularPath = null;
            ImFontConfig* fontCfg = ImGuiNative.ImFontConfig_ImFontConfig();
            try
            {
                var cfgPtr = new ImFontConfigPtr(fontCfg);
                cfgPtr.OversampleH = 3;
                cfgPtr.OversampleV = 1;
                cfgPtr.PixelSnapH = false;
                cfgPtr.RasterizerMultiply = 1f;

                for (int i = 0; i < regularCandidates.Length; i++)
                {
                    if (!string.IsNullOrEmpty(regularCandidates[i]) && File.Exists(regularCandidates[i]))
                    {
                        io.Fonts.AddFontFromFileTTF(regularCandidates[i], BaseFontSizePx, cfgPtr, ref glyphRanges[0]);
                        loadedRegularPath = regularCandidates[i];
                        LoadedRegularFontName = Path.GetFileName(regularCandidates[i]);
                        break;
                    }
                }
            }
            finally
            {
                ImGuiNative.ImFontConfig_destroy(fontCfg);
            }

            if (loadedRegularPath == null)
                io.Fonts.AddFontDefault();

            for (int i = 0; i < boldCandidates.Length; i++)
            {
                if (!string.IsNullOrEmpty(boldCandidates[i]) && File.Exists(boldCandidates[i]))
                {
                    if (MsrImGuiFonts.AppendNativeFonts(io, boldCandidates[i], BaseFontSizePx, loadedRegularPath))
                        break;
                }
            }

            UploadFontTexture(io);
        }

        /// <summary>
        /// Mirrors Stationeers' serialized <c>DefaultStyle.asset</c> non-color style baseline so any style field
        /// not explicitly overridden by <see cref="MsrImGuiStyle.PushConsoleStyle"/> matches live Stationeers 1:1.
        /// </summary>
        private static void ApplyStationeersDefaultStyle(ImGuiStylePtr style)
        {
            style.Alpha = 1f;
            style.DisabledAlpha = 0.5f;
            style.WindowPadding = new Vector2(8f, 8f);
            style.WindowRounding = 7f;
            style.WindowBorderSize = 1f;
            style.WindowMinSize = new Vector2(32f, 32f);
            style.WindowTitleAlign = new Vector2(0f, 0.5f);
            style.WindowMenuButtonPosition = ImGuiDir.Left;
            style.ChildRounding = 0f;
            style.ChildBorderSize = 1f;
            style.PopupRounding = 0f;
            style.PopupBorderSize = 1f;
            style.FramePadding = new Vector2(4f, 3f);
            style.FrameRounding = 0f;
            style.FrameBorderSize = 0f;
            style.ItemSpacing = new Vector2(8f, 4f);
            style.ItemInnerSpacing = new Vector2(4f, 4f);
            style.CellPadding = Vector2.zero;
            style.TouchExtraPadding = Vector2.zero;
            style.IndentSpacing = 21f;
            style.ColumnsMinSpacing = 6f;
            style.ScrollbarSize = 14f;
            style.ScrollbarRounding = 9f;
            style.GrabMinSize = 10f;
            style.GrabRounding = 0f;
            style.LogSliderDeadzone = 0f;
            style.TabRounding = 4f;
            style.TabBorderSize = 0f;
            style.TabMinWidthForCloseButton = 0f;
            style.ColorButtonPosition = ImGuiDir.Right;
            style.ButtonTextAlign = new Vector2(0.5f, 0.5f);
            style.SelectableTextAlign = Vector2.zero;
            style.DisplayWindowPadding = new Vector2(19f, 19f);
            style.DisplaySafeAreaPadding = new Vector2(3f, 3f);
            style.MouseCursorScale = 1f;
            style.AntiAliasedLines = true;
            style.AntiAliasedLinesUseTex = false;
            style.AntiAliasedFill = true;
            style.CurveTessellationTol = 1.25f;
            style.CircleTessellationMaxError = 1.6f;
        }

        private static string ResolveStationeersDirMetadata()
        {
            try
            {
                object[] attrs = typeof(NativeGlWindow).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false);
                for (int i = 0; i < attrs.Length; i++)
                {
                    if (attrs[i] is System.Reflection.AssemblyMetadataAttribute m &&
                        string.Equals(m.Key, "StationeersDir", StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrEmpty(m.Value))
                        return m.Value;
                }
            }
            catch { }
            return null;
        }

        private unsafe void UploadFontTexture(ImGuiIOPtr io)
        {
            byte* pixels;
            int texW, texH, bpp;
            io.Fonts.GetTexDataAsRGBA32(out pixels, out texW, out texH, out bpp);

            uint texId = 0;
            glGenTextures(1, &texId);
            glBindTexture(GL_TEXTURE_2D, texId);
            // Match Stationeers TextureManager.CreateAtlasTexture (FilterMode.Point) so any accidental
            // bitmap font stretching is immediately obvious in UiPreview just like in live Stationeers.
            glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_NEAREST);
            glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_NEAREST);
            glPixelStorei(GL_UNPACK_ROW_LENGTH, 0);
            glTexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, texW, texH, 0, GL_RGBA, GL_UNSIGNED_BYTE, (IntPtr)pixels);
            glBindTexture(GL_TEXTURE_2D, 0);

            _fontTextureId = texId;
            io.Fonts.SetTexID((IntPtr)texId);
        }

        public void SetClientSize(int width, int height)
        {
            width = Math.Max(640, width);
            height = Math.Max(420, height);
            uint style = (uint)GetWindowLongPtr(_hwnd, GWL_STYLE).ToInt64();
            var rc = new RECT { Left = 0, Top = 0, Right = width, Bottom = height };
            AdjustWindowRectEx(ref rc, style, false, 0);
            SetWindowPos(_hwnd, IntPtr.Zero, 0, 0, rc.Right - rc.Left, rc.Bottom - rc.Top,
                SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE);
            Width = width;
            Height = height;
        }

        public bool PumpEvents()
        {
            while (PeekMessage(out MSG msg, IntPtr.Zero, 0, 0, PM_REMOVE))
            {
                if (msg.message == WM_QUIT)
                {
                    _closing = true;
                    return false;
                }
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
            return !_closing;
        }

        public void BeginFrame(float dt)
        {
            ImGuiIOPtr io = ImGui.GetIO();
            io.DisplaySize = new Vector2(Width, Height);
            io.DisplayFramebufferScale = new Vector2(1f, 1f);
            io.DeltaTime = dt > 0.0001f && dt < 0.5f ? dt : (1f / 60f);
            ImGui.NewFrame();
        }

        public unsafe void EndFrameAndRender(bool swapBuffers = true)
        {
            ImGui.Render();

            glViewport(0, 0, Width, Height);
            glClearColor(0.035f, 0.042f, 0.052f, 1f);
            glClear(GL_COLOR_BUFFER_BIT);

            ImDrawDataPtr drawData = ImGui.GetDrawData();
            if (drawData.NativePtr != null && drawData.Valid && drawData.CmdListsCount > 0)
            {
                int fbW = (int)(drawData.DisplaySize.x * drawData.FramebufferScale.x);
                int fbH = (int)(drawData.DisplaySize.y * drawData.FramebufferScale.y);
                if (fbW > 0 && fbH > 0)
                {
                    glEnable(GL_BLEND);
                    glBlendFunc(GL_SRC_ALPHA, GL_ONE_MINUS_SRC_ALPHA);
                    glDisable(GL_CULL_FACE);
                    glDisable(GL_DEPTH_TEST);
                    glDisable(GL_LIGHTING);
                    glEnable(GL_SCISSOR_TEST);
                    glEnable(GL_TEXTURE_2D);
                    glPolygonMode(GL_FRONT_AND_BACK, GL_FILL);
                    glTexEnvi(GL_TEXTURE_ENV, GL_TEXTURE_ENV_MODE, GL_MODULATE);

                    glEnableClientState(GL_VERTEX_ARRAY);
                    glEnableClientState(GL_TEXTURE_COORD_ARRAY);
                    glEnableClientState(GL_COLOR_ARRAY);

                    glViewport(0, 0, fbW, fbH);
                    glMatrixMode(GL_PROJECTION);
                    glLoadIdentity();
                    glOrtho(
                        drawData.DisplayPos.x,
                        drawData.DisplayPos.x + drawData.DisplaySize.x,
                        drawData.DisplayPos.y + drawData.DisplaySize.y,
                        drawData.DisplayPos.y,
                        -1.0,
                        1.0);
                    glMatrixMode(GL_MODELVIEW);
                    glLoadIdentity();

                    Vector2 clipOff = drawData.DisplayPos;
                    Vector2 clipScale = drawData.FramebufferScale;
                    int stride = sizeof(ImDrawVert);

                    for (int n = 0; n < drawData.CmdListsCount; n++)
                    {
                        ImDrawListPtr cmdList = drawData.CmdListsRange[n];
                        byte* vtxData = (byte*)cmdList.VtxBuffer.Data;
                        ushort* idxData = (ushort*)cmdList.IdxBuffer.Data;

                        for (int cmdi = 0; cmdi < cmdList.CmdBuffer.Size; cmdi++)
                        {
                            ImDrawCmdPtr pcmd = cmdList.CmdBuffer[cmdi];
                            if (pcmd.ElemCount == 0) continue;

                            float clipX1 = (pcmd.ClipRect.x - clipOff.x) * clipScale.x;
                            float clipY1 = (pcmd.ClipRect.y - clipOff.y) * clipScale.y;
                            float clipX2 = (pcmd.ClipRect.z - clipOff.x) * clipScale.x;
                            float clipY2 = (pcmd.ClipRect.w - clipOff.y) * clipScale.y;
                            if (clipX2 <= clipX1 || clipY2 <= clipY1) continue;

                            int sx = (int)clipX1;
                            int sy = (int)(fbH - clipY2);
                            int sw = (int)(clipX2 - clipX1);
                            int sh = (int)(clipY2 - clipY1);
                            glScissor(sx, sy, sw, sh);

                            uint texId = (uint)(ulong)pcmd.GetTexID();
                            glBindTexture(GL_TEXTURE_2D, texId != 0 ? texId : _fontTextureId);

                            byte* vtxBase = vtxData + (int)pcmd.VtxOffset * stride;
                            ushort* idxBase = idxData + (int)pcmd.IdxOffset;
                            glVertexPointer(2, GL_FLOAT, stride, (IntPtr)(vtxBase + 0));
                            glTexCoordPointer(2, GL_FLOAT, stride, (IntPtr)(vtxBase + 8));
                            glColorPointer(4, GL_UNSIGNED_BYTE, stride, (IntPtr)(vtxBase + 16));
                            glDrawElements(GL_TRIANGLES, (int)pcmd.ElemCount, GL_UNSIGNED_SHORT, (IntPtr)idxBase);
                        }
                    }

                    glDisableClientState(GL_COLOR_ARRAY);
                    glDisableClientState(GL_TEXTURE_COORD_ARRAY);
                    glDisableClientState(GL_VERTEX_ARRAY);
                    glDisable(GL_SCISSOR_TEST);
                }
            }

            if (swapBuffers)
                SwapBuffers(_hdc);
        }

        public unsafe void CaptureFramebufferPng(string outputPath)
        {
            string dir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            int w = Width;
            int h = Height;
            byte[] raw = new byte[w * h * 4];
            glFinish();
            glPixelStorei(GL_PACK_ALIGNMENT, 1);
            fixed (byte* ptr = raw)
            {
                glReadPixels(0, 0, w, h, GL_BGRA, GL_UNSIGNED_BYTE, (IntPtr)ptr);
            }

            using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            {
                BitmapData data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                try
                {
                    int rowBytes = w * 4;
                    byte* dstBase = (byte*)data.Scan0;
                    for (int y = 0; y < h; y++)
                    {
                        int srcRow = (h - 1 - y) * rowBytes;
                        byte* dstRow = dstBase + y * data.Stride;
                        for (int x = 0; x < rowBytes; x += 4)
                        {
                            dstRow[x + 0] = raw[srcRow + x + 0];
                            dstRow[x + 1] = raw[srcRow + x + 1];
                            dstRow[x + 2] = raw[srcRow + x + 2];
                            dstRow[x + 3] = 255;
                        }
                    }
                }
                finally
                {
                    bmp.UnlockBits(data);
                }
                bmp.Save(outputPath, ImageFormat.Png);
            }
        }

        private IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            if (_imguiCtx != IntPtr.Zero)
            {
                ImGuiIOPtr io = ImGui.GetIO();
                switch (msg)
                {
                    case WM_SIZE:
                        int nw = (int)(lParam.ToInt64() & 0xFFFF);
                        int nh = (int)((lParam.ToInt64() >> 16) & 0xFFFF);
                        if (nw > 0 && nh > 0)
                        {
                            Width = nw;
                            Height = nh;
                        }
                        break;

                    case WM_MOUSEMOVE:
                    {
                        short mx = (short)(lParam.ToInt64() & 0xFFFF);
                        short my = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
                        io.AddMousePosEvent(mx, my);
                        break;
                    }
                    case WM_LBUTTONDOWN:
                    case WM_LBUTTONDBLCLK:
                        SetCapture(hwnd);
                        io.AddMouseButtonEvent(0, true);
                        break;
                    case WM_LBUTTONUP:
                        ReleaseCapture();
                        io.AddMouseButtonEvent(0, false);
                        break;
                    case WM_RBUTTONDOWN:
                    case WM_RBUTTONDBLCLK:
                        io.AddMouseButtonEvent(1, true);
                        break;
                    case WM_RBUTTONUP:
                        io.AddMouseButtonEvent(1, false);
                        break;
                    case WM_MBUTTONDOWN:
                    case WM_MBUTTONDBLCLK:
                        io.AddMouseButtonEvent(2, true);
                        break;
                    case WM_MBUTTONUP:
                        io.AddMouseButtonEvent(2, false);
                        break;
                    case WM_MOUSEWHEEL:
                    {
                        short delta = (short)((wParam.ToInt64() >> 16) & 0xFFFF);
                        io.AddMouseWheelEvent(0f, delta / 120f);
                        break;
                    }
                    case WM_MOUSEHWHEEL:
                    {
                        short delta = (short)((wParam.ToInt64() >> 16) & 0xFFFF);
                        io.AddMouseWheelEvent(delta / 120f, 0f);
                        break;
                    }
                    case WM_KEYDOWN:
                    case WM_SYSKEYDOWN:
                        UpdateModifierKeys(io);
                        MapKeyEvent(io, (int)wParam.ToInt64(), true);
                        break;
                    case WM_KEYUP:
                    case WM_SYSKEYUP:
                        UpdateModifierKeys(io);
                        MapKeyEvent(io, (int)wParam.ToInt64(), false);
                        break;
                    case WM_CHAR:
                    {
                        uint ch = (uint)wParam.ToInt64();
                        if (ch >= 32)
                            io.AddInputCharacterUTF16((ushort)ch);
                        break;
                    }
                    case WM_SETFOCUS:
                        io.AddFocusEvent(true);
                        break;
                    case WM_KILLFOCUS:
                        io.AddFocusEvent(false);
                        break;
                }
            }

            if (msg == WM_GETMINMAXINFO && lParam != IntPtr.Zero)
            {
                MINMAXINFO mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
                mmi.ptMaxTrackSize.X = Math.Max(mmi.ptMaxTrackSize.X, 4200);
                mmi.ptMaxTrackSize.Y = Math.Max(mmi.ptMaxTrackSize.Y, 2400);
                Marshal.StructureToPtr(mmi, lParam, false);
                return IntPtr.Zero;
            }

            if (msg == WM_CLOSE)
            {
                _closing = true;
                DestroyWindow(hwnd);
                return IntPtr.Zero;
            }
            if (msg == WM_DESTROY)
            {
                _closing = true;
                PostQuitMessage(0);
                return IntPtr.Zero;
            }

            return DefWindowProc(hwnd, msg, wParam, lParam);
        }

        private static void UpdateModifierKeys(ImGuiIOPtr io)
        {
            io.AddKeyEvent(ImGuiKey.ModCtrl, (GetKeyState(VK_CONTROL) & 0x8000) != 0);
            io.AddKeyEvent(ImGuiKey.ModShift, (GetKeyState(VK_SHIFT) & 0x8000) != 0);
            io.AddKeyEvent(ImGuiKey.ModAlt, (GetKeyState(VK_MENU) & 0x8000) != 0);
        }

        private static void MapKeyEvent(ImGuiIOPtr io, int vk, bool down)
        {
            ImGuiKey key = ImGuiKey.None;
            switch (vk)
            {
                case 0x09: key = ImGuiKey.Tab; break;
                case 0x25: key = ImGuiKey.LeftArrow; break;
                case 0x27: key = ImGuiKey.RightArrow; break;
                case 0x26: key = ImGuiKey.UpArrow; break;
                case 0x28: key = ImGuiKey.DownArrow; break;
                case 0x21: key = ImGuiKey.PageUp; break;
                case 0x22: key = ImGuiKey.PageDown; break;
                case 0x24: key = ImGuiKey.Home; break;
                case 0x23: key = ImGuiKey.End; break;
                case 0x2D: key = ImGuiKey.Insert; break;
                case 0x2E: key = ImGuiKey.Delete; break;
                case 0x08: key = ImGuiKey.Backspace; break;
                case 0x20: key = ImGuiKey.Space; break;
                case 0x0D: key = ImGuiKey.Enter; break;
                case 0x1B: key = ImGuiKey.Escape; break;
                case 0x41: key = ImGuiKey.A; break;
                case 0x43: key = ImGuiKey.C; break;
                case 0x56: key = ImGuiKey.V; break;
                case 0x58: key = ImGuiKey.X; break;
                case 0x59: key = ImGuiKey.Y; break;
                case 0x5A: key = ImGuiKey.Z; break;
            }
            if (key != ImGuiKey.None)
                io.AddKeyEvent(key, down);
        }

        public unsafe void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            if (_fontTextureId != 0 && _hglrc != IntPtr.Zero)
            {
                uint id = _fontTextureId;
                glDeleteTextures(1, &id);
                _fontTextureId = 0;
            }
            if (_imguiCtx != IntPtr.Zero)
            {
                ImGui.DestroyContext(_imguiCtx);
                _imguiCtx = IntPtr.Zero;
            }
            if (_glyphRangesPinned)
            {
                _glyphRangesPin.Free();
                _glyphRangesPinned = false;
            }
            if (_hglrc != IntPtr.Zero)
            {
                wglMakeCurrent(IntPtr.Zero, IntPtr.Zero);
                wglDeleteContext(_hglrc);
                _hglrc = IntPtr.Zero;
            }
            if (_hdc != IntPtr.Zero && _hwnd != IntPtr.Zero)
            {
                ReleaseDC(_hwnd, _hdc);
                _hdc = IntPtr.Zero;
            }
            if (_hwnd != IntPtr.Zero)
            {
                DestroyWindow(_hwnd);
                _hwnd = IntPtr.Zero;
            }
        }

        // =====================================================================
        // Win32 + OpenGL 1.1 P/Invoke Declarations
        // =====================================================================
        private delegate IntPtr WndProcDelegate(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

        private const uint CS_VREDRAW = 0x0001;
        private const uint CS_HREDRAW = 0x0002;
        private const uint CS_OWNDC = 0x0020;
        private const uint WS_OVERLAPPEDWINDOW = 0x00CF0000;
        private const uint WS_POPUP = 0x80000000;
        private const uint WS_VISIBLE = 0x10000000;
        private const int CW_USEDEFAULT = unchecked((int)0x80000000);
        private const int SW_SHOW = 5;
        private const int IDC_ARROW = 32512;
        private const int GWL_STYLE = -16;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint PM_REMOVE = 0x0001;

        private const uint WM_DESTROY = 0x0002;
        private const uint WM_SIZE = 0x0005;
        private const uint WM_SETFOCUS = 0x0007;
        private const uint WM_KILLFOCUS = 0x0008;
        private const uint WM_CLOSE = 0x0010;
        private const uint WM_QUIT = 0x0012;
        private const uint WM_GETMINMAXINFO = 0x0024;
        private const uint WM_KEYDOWN = 0x0100;
        private const uint WM_KEYUP = 0x0101;
        private const uint WM_CHAR = 0x0102;
        private const uint WM_SYSKEYDOWN = 0x0104;
        private const uint WM_SYSKEYUP = 0x0105;
        private const uint WM_MOUSEMOVE = 0x0200;
        private const uint WM_LBUTTONDOWN = 0x0201;
        private const uint WM_LBUTTONUP = 0x0202;
        private const uint WM_LBUTTONDBLCLK = 0x0203;
        private const uint WM_RBUTTONDOWN = 0x0204;
        private const uint WM_RBUTTONUP = 0x0205;
        private const uint WM_RBUTTONDBLCLK = 0x0206;
        private const uint WM_MBUTTONDOWN = 0x0207;
        private const uint WM_MBUTTONUP = 0x0208;
        private const uint WM_MBUTTONDBLCLK = 0x0209;
        private const uint WM_MOUSEWHEEL = 0x020A;
        private const uint WM_MOUSEHWHEEL = 0x020E;

        private const int VK_SHIFT = 0x10;
        private const int VK_CONTROL = 0x11;
        private const int VK_MENU = 0x12;

        private const uint PFD_DOUBLEBUFFER = 0x00000001;
        private const uint PFD_DRAW_TO_WINDOW = 0x00000004;
        private const uint PFD_SUPPORT_OPENGL = 0x00000020;
        private const byte PFD_TYPE_RGBA = 0;
        private const byte PFD_MAIN_PLANE = 0;

        private const uint GL_COLOR_BUFFER_BIT = 0x00004000;
        private const uint GL_TRIANGLES = 0x0004;
        private const uint GL_UNSIGNED_BYTE = 0x1401;
        private const uint GL_UNSIGNED_SHORT = 0x1403;
        private const uint GL_FLOAT = 0x1406;
        private const uint GL_FRONT_AND_BACK = 0x0408;
        private const uint GL_FILL = 0x1B02;
        private const uint GL_CULL_FACE = 0x0B44;
        private const uint GL_DEPTH_TEST = 0x0B71;
        private const uint GL_LIGHTING = 0x0B50;
        private const uint GL_BLEND = 0x0BE2;
        private const uint GL_SCISSOR_TEST = 0x0C11;
        private const uint GL_TEXTURE_2D = 0x0DE1;
        private const uint GL_SRC_ALPHA = 0x0302;
        private const uint GL_ONE_MINUS_SRC_ALPHA = 0x0303;
        private const uint GL_MODELVIEW = 0x1700;
        private const uint GL_PROJECTION = 0x1701;
        private const uint GL_TEXTURE_ENV = 0x2300;
        private const uint GL_TEXTURE_ENV_MODE = 0x2200;
        private const int GL_MODULATE = 0x2100;
        private const uint GL_TEXTURE_MAG_FILTER = 0x2800;
        private const uint GL_TEXTURE_MIN_FILTER = 0x2801;
        private const int GL_NEAREST = 0x2600;
        private const int GL_LINEAR = 0x2601;
        private const uint GL_UNPACK_ROW_LENGTH = 0x0CF2;
        private const uint GL_PACK_ALIGNMENT = 0x0D05;
        private const uint GL_RGBA = 0x1908;
        private const uint GL_BGRA = 0x80E1;
        private const uint GL_VERTEX_ARRAY = 0x8074;
        private const uint GL_COLOR_ARRAY = 0x8076;
        private const uint GL_TEXTURE_COORD_ARRAY = 0x8078;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WNDCLASSEX
        {
            public uint cbSize;
            public uint style;
            public IntPtr lpfnWndProc;
            public int cbClsExtra;
            public int cbWndExtra;
            public IntPtr hInstance;
            public IntPtr hIcon;
            public IntPtr hCursor;
            public IntPtr hbrBackground;
            public string lpszMenuName;
            public string lpszClassName;
            public IntPtr hIconSm;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MINMAXINFO
        {
            public POINT ptReserved;
            public POINT ptMaxSize;
            public POINT ptMaxPosition;
            public POINT ptMinTrackSize;
            public POINT ptMaxTrackSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSG
        {
            public IntPtr hwnd;
            public uint message;
            public IntPtr wParam;
            public IntPtr lParam;
            public uint time;
            public POINT pt;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PIXELFORMATDESCRIPTOR
        {
            public ushort nSize, nVersion;
            public uint dwFlags;
            public byte iPixelType, cColorBits, cRedBits, cRedShift, cGreenBits, cGreenShift, cBlueBits, cBlueShift;
            public byte cAlphaBits, cAlphaShift, cAccumBits, cAccumRedBits, cAccumGreenBits, cAccumBlueBits, cAccumAlphaBits;
            public byte cDepthBits, cStencilBits, cAuxBuffers, iLayerType, bReserved;
            public uint dwLayerMask, dwVisibleMask, dwDamageMask;
        }

        [DllImport("user32.dll")] private static extern bool SetProcessDPIAware();
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string lpModuleName);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern ushort RegisterClassEx(ref WNDCLASSEX lpwcx);
        [DllImport("user32.dll")] private static extern IntPtr LoadCursor(IntPtr hInstance, IntPtr lpCursorName);
        [DllImport("user32.dll")] private static extern bool AdjustWindowRectEx(ref RECT lpRect, uint dwStyle, bool bMenu, uint dwExStyle);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateWindowEx(uint exStyle, string className, string windowName, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll")] private static extern bool UpdateWindow(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("user32.dll")] private static extern bool PeekMessage(out MSG lpMsg, IntPtr hWnd, uint min, uint max, uint remove);
        [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG lpMsg);
        [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref MSG lpMsg);
        [DllImport("user32.dll")] private static extern IntPtr DefWindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] private static extern void PostQuitMessage(int exitCode);
        [DllImport("user32.dll")] private static extern IntPtr SetCapture(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool ReleaseCapture();
        [DllImport("user32.dll")] private static extern short GetKeyState(int nVirtKey);
        [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

        [DllImport("gdi32.dll", SetLastError = true)] private static extern int ChoosePixelFormat(IntPtr hdc, ref PIXELFORMATDESCRIPTOR ppfd);
        [DllImport("gdi32.dll", SetLastError = true)] private static extern bool SetPixelFormat(IntPtr hdc, int iPixelFormat, ref PIXELFORMATDESCRIPTOR ppfd);
        [DllImport("gdi32.dll")] private static extern bool SwapBuffers(IntPtr hdc);

        [DllImport("opengl32.dll", SetLastError = true)] private static extern IntPtr wglCreateContext(IntPtr hdc);
        [DllImport("opengl32.dll", SetLastError = true)] private static extern bool wglMakeCurrent(IntPtr hdc, IntPtr hglrc);
        [DllImport("opengl32.dll")] private static extern bool wglDeleteContext(IntPtr hglrc);
        [DllImport("opengl32.dll")] private static extern void glViewport(int x, int y, int width, int height);
        [DllImport("opengl32.dll")] private static extern void glScissor(int x, int y, int width, int height);
        [DllImport("opengl32.dll")] private static extern void glClearColor(float r, float g, float b, float a);
        [DllImport("opengl32.dll")] private static extern void glClear(uint mask);
        [DllImport("opengl32.dll")] private static extern void glEnable(uint cap);
        [DllImport("opengl32.dll")] private static extern void glDisable(uint cap);
        [DllImport("opengl32.dll")] private static extern void glBlendFunc(uint sfactor, uint dfactor);
        [DllImport("opengl32.dll")] private static extern void glPolygonMode(uint face, uint mode);
        [DllImport("opengl32.dll")] private static extern void glMatrixMode(uint mode);
        [DllImport("opengl32.dll")] private static extern void glLoadIdentity();
        [DllImport("opengl32.dll")] private static extern void glOrtho(double l, double r, double b, double t, double zNear, double zFar);
        [DllImport("opengl32.dll")] private static extern void glEnableClientState(uint array);
        [DllImport("opengl32.dll")] private static extern void glDisableClientState(uint array);
        [DllImport("opengl32.dll")] private static extern void glVertexPointer(int size, uint type, int stride, IntPtr pointer);
        [DllImport("opengl32.dll")] private static extern void glTexCoordPointer(int size, uint type, int stride, IntPtr pointer);
        [DllImport("opengl32.dll")] private static extern void glColorPointer(int size, uint type, int stride, IntPtr pointer);
        [DllImport("opengl32.dll")] private static extern void glDrawElements(uint mode, int count, uint type, IntPtr indices);
        [DllImport("opengl32.dll")] private static extern unsafe void glGenTextures(int n, uint* textures);
        [DllImport("opengl32.dll")] private static extern unsafe void glDeleteTextures(int n, uint* textures);
        [DllImport("opengl32.dll")] private static extern void glBindTexture(uint target, uint texture);
        [DllImport("opengl32.dll")] private static extern void glTexParameteri(uint target, uint pname, int param);
        [DllImport("opengl32.dll")] private static extern void glTexEnvi(uint target, uint pname, int param);
        [DllImport("opengl32.dll")] private static extern void glPixelStorei(uint pname, int param);
        [DllImport("opengl32.dll")] private static extern void glTexImage2D(uint target, int level, uint internalformat, int width, int height, int border, uint format, uint type, IntPtr pixels);
        [DllImport("opengl32.dll")] private static extern void glReadPixels(int x, int y, int width, int height, uint format, uint type, IntPtr pixels);
        [DllImport("opengl32.dll")] private static extern void glFinish();
    }
}
