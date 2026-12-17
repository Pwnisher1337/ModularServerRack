using System;
using ImGuiNET;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Fixed-capacity circular float telemetry buffer for sparklines and time-series plots.
    /// </summary>
    internal sealed class MsrRingSeries
    {
        private readonly float[] _samples;
        private int _head;
        private int _count;

        public int Capacity => _samples.Length;
        public int Count => _count;

        public float Latest => _count > 0 ? this[_count - 1] : 0f;

        public float Min
        {
            get
            {
                if (_count == 0) return 0f;
                float m = float.MaxValue;
                for (int i = 0; i < _count; i++)
                {
                    float v = this[i];
                    if (v < m) m = v;
                }
                return m;
            }
        }

        public float Max
        {
            get
            {
                if (_count == 0) return 0f;
                float m = float.MinValue;
                for (int i = 0; i < _count; i++)
                {
                    float v = this[i];
                    if (v > m) m = v;
                }
                return m;
            }
        }

        public float this[int index]
        {
            get
            {
                if (index < 0 || index >= _count)
                    throw new ArgumentOutOfRangeException(nameof(index));
                int start = (_head - _count + _samples.Length) % _samples.Length;
                return _samples[(start + index) % _samples.Length];
            }
        }

        public MsrRingSeries(int capacity = 120)
        {
            _samples = new float[Mathf.Max(4, capacity)];
        }

        public void Push(float value)
        {
            _samples[_head] = value;
            _head = (_head + 1) % _samples.Length;
            if (_count < _samples.Length)
                _count++;
        }

        public void Clear()
        {
            _head = 0;
            _count = 0;
            Array.Clear(_samples, 0, _samples.Length);
        }
    }

    internal readonly struct MsrChartSeriesSpec
    {
        public readonly string Label;
        public readonly MsrRingSeries Data;
        public readonly Vector4 Color;

        public MsrChartSeriesSpec(string label, MsrRingSeries data, Vector4 color)
        {
            Label = label;
            Data = data;
            Color = color;
        }
    }

    /// <summary>
    /// Vector Dear ImGui telemetry charting primitives (sparklines and multi-series rolling plots)
    /// for inline cluster monitoring, detachable pop-out windows, and AI training loss curves.
    /// </summary>
    internal static class MsrImGuiCharts
    {
        public static void Sparkline(
            string id,
            MsrRingSeries series,
            Vector4 lineColor,
            float width,
            float height,
            float minY = float.NaN,
            float maxY = float.NaN,
            string overlayText = null)
        {
            ImGui.PushID(id);
            float w = Mathf.Max(40f, width > 0f ? width : ImGui.GetContentRegionAvail().x);
            float h = Mathf.Max(20f, height);
            Vector2 pos = ImGui.GetCursorScreenPos();
            Vector2 max = pos + new Vector2(w, h);

            ImGui.InvisibleButton("##Spark", new Vector2(w, h));
            ImDrawListPtr dl = ImGui.GetWindowDrawList();

            dl.AddRectFilled(pos, max, MsrImGuiStyle.ToU32(MsrImGuiStyle.ChildBg), 4f);
            dl.AddRect(pos, max, MsrImGuiStyle.ToU32(MsrImGuiStyle.BorderSubtle), 4f, 1f);

            if (series != null && series.Count >= 2)
            {
                ResolveBounds(minY, maxY, series, out float lo, out float hi);
                float span = Mathf.Max(1e-4f, hi - lo);
                float padX = 4f;
                float padY = 4f;
                float plotW = Mathf.Max(8f, w - padX * 2f);
                float plotH = Mathf.Max(6f, h - padY * 2f);
                int n = series.Count;
                uint colU32 = MsrImGuiStyle.WithAlpha(lineColor, 0.95f);

                Vector2 prev = PointForSample(pos, padX, padY, plotW, plotH, 0, n, series[0], lo, span);
                for (int i = 1; i < n; i++)
                {
                    Vector2 cur = PointForSample(pos, padX, padY, plotW, plotH, i, n, series[i], lo, span);
                    dl.AddLine(prev, cur, colU32, 1.6f);
                    prev = cur;
                }
                dl.AddCircleFilled(prev, 2.5f, MsrImGuiStyle.ToU32(lineColor), 8);
            }

            if (!string.IsNullOrEmpty(overlayText))
            {
                string fit = MsrImGuiWidgets.TruncateToWidth(overlayText, w - 10f);
                dl.AddText(pos + new Vector2(5f, 3f), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary), fit);
            }

            ImGui.PopID();
        }

        public static void TimeSeriesPlot(
            string id,
            string title,
            float height,
            float minY,
            float maxY,
            string unitSuffix,
            float warnThreshold = float.NaN,
            params MsrChartSeriesSpec[] series)
        {
            TimeSeriesPlotInternal(id, title, height, minY, maxY, unitSuffix, warnThreshold, "F1", series);
        }

        public static void TimeSeriesPlot(
            string id,
            string title,
            float height,
            float minY,
            float maxY,
            string unitSuffix,
            float warnThreshold,
            string valueFormat,
            params MsrChartSeriesSpec[] series)
        {
            TimeSeriesPlotInternal(id, title, height, minY, maxY, unitSuffix, warnThreshold, valueFormat, series);
        }

        private static void TimeSeriesPlotInternal(
            string id,
            string title,
            float height,
            float minY,
            float maxY,
            string unitSuffix,
            float warnThreshold,
            string valueFormat,
            MsrChartSeriesSpec[] series)
        {
            string fmt = string.IsNullOrEmpty(valueFormat) ? "F1" : valueFormat;
            string tipFmt = string.Equals(fmt, "F1", StringComparison.Ordinal) ? "F2" : fmt;

            ImGui.PushID(id);
            float lineH = MsrImGuiWidgets.LineHeight;
            float w = Mathf.Max(140f, ImGui.GetContentRegionAvail().x);
            float h = Mathf.Max(80f, height);

            bool hasTitle = !string.IsNullOrEmpty(title);
            float headerH = hasTitle ? (lineH + 4f) : 0f;
            Vector2 outerPos = ImGui.GetCursorScreenPos();
            if (hasTitle)
                ImGui.Dummy(new Vector2(w, headerH));

            Vector2 pos = ImGui.GetCursorScreenPos();
            Vector2 max = pos + new Vector2(w, h);
            ImGui.InvisibleButton("##PlotCanvas", new Vector2(w, h));
            bool hovered = ImGui.IsItemHovered();
            ImDrawListPtr dl = ImGui.GetWindowDrawList();

            dl.AddRectFilled(pos, max, MsrImGuiStyle.ToU32(MsrImGuiStyle.ChildBg), 5f);
            dl.AddRect(pos, max, MsrImGuiStyle.ToU32(MsrImGuiStyle.Border), 5f, 1f);

            // Resolve shared Y range across all series
            float lo = float.IsNaN(minY) ? float.MaxValue : minY;
            float hi = float.IsNaN(maxY) ? float.MinValue : maxY;
            bool needLo = float.IsNaN(minY);
            bool needHi = float.IsNaN(maxY);
            int maxSamples = 0;

            if (series != null)
            {
                for (int s = 0; s < series.Length; s++)
                {
                    MsrRingSeries data = series[s].Data;
                    if (data == null || data.Count == 0) continue;
                    if (data.Count > maxSamples) maxSamples = data.Count;
                    if (needLo) lo = Mathf.Min(lo, data.Min);
                    if (needHi) hi = Mathf.Max(hi, data.Max);
                }
            }
            if (!float.IsNaN(warnThreshold))
            {
                if (needLo) lo = Mathf.Min(lo, warnThreshold);
                if (needHi) hi = Mathf.Max(hi, warnThreshold);
            }
            if (lo > hi || float.IsInfinity(lo) || float.IsInfinity(hi))
            {
                lo = 0f;
                hi = 1f;
            }
            if (Mathf.Abs(hi - lo) < 1e-3f)
                hi = lo + 1f;
            float span = hi - lo;

            const float padL = 8f;
            const float padR = 8f;
            const float padTop = 8f;
            const float padBot = 8f;
            float plotW = Mathf.Max(20f, w - padL - padR);
            float plotH = Mathf.Max(20f, h - padTop - padBot);

            // Subtle horizontal gridlines + edge labels
            uint gridU32 = MsrImGuiStyle.WithAlpha(MsrImGuiStyle.BorderSubtle, 0.45f);
            for (int g = 0; g <= 2; g++)
            {
                float frac = g * 0.5f;
                float gy = pos.y + padTop + plotH * (1f - frac);
                dl.AddLine(new Vector2(pos.x + padL, gy), new Vector2(pos.x + padL + plotW, gy), gridU32, 1f);
            }
            dl.AddText(new Vector2(pos.x + padL + 2f, pos.y + padTop), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted),
                $"{hi.ToString(fmt)}{unitSuffix}");
            dl.AddText(new Vector2(pos.x + padL + 2f, pos.y + h - padBot - lineH), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted),
                $"{lo.ToString(fmt)}{unitSuffix}");

            // Optional warning threshold line
            if (!float.IsNaN(warnThreshold) && warnThreshold >= lo && warnThreshold <= hi)
            {
                float ty = pos.y + padTop + plotH * (1f - (warnThreshold - lo) / span);
                dl.AddLine(new Vector2(pos.x + padL, ty), new Vector2(pos.x + padL + plotW, ty),
                    MsrImGuiStyle.WithAlpha(MsrImGuiStyle.StatusWarn, 0.80f), 1.2f);
            }

            // Polylines per series
            if (series != null && maxSamples >= 2)
            {
                for (int s = 0; s < series.Length; s++)
                {
                    MsrRingSeries data = series[s].Data;
                    if (data == null || data.Count < 2) continue;
                    int n = data.Count;
                    uint colU32 = MsrImGuiStyle.WithAlpha(series[s].Color, 0.95f);
                    Vector2 prev = PointForSample(pos, padL, padTop, plotW, plotH, 0, n, data[0], lo, span);
                    for (int i = 1; i < n; i++)
                    {
                        Vector2 cur = PointForSample(pos, padL, padTop, plotW, plotH, i, n, data[i], lo, span);
                        dl.AddLine(prev, cur, colU32, 1.8f);
                        prev = cur;
                    }
                    dl.AddCircleFilled(prev, 2.8f, MsrImGuiStyle.ToU32(series[s].Color), 8);
                }
            }

            // Mouse-X scrub crosshair + pinned sample dots (values render cleanly in the fixed chart header)
            bool scrubActive = hovered && MsrUiRuntime.CursorVisible && series != null && maxSamples >= 2;
            float scrubT = 1f;
            if (scrubActive)
            {
                float mx = Mathf.Clamp(ImGui.GetIO().MousePos.x, pos.x + padL, pos.x + padL + plotW);
                scrubT = (mx - (pos.x + padL)) / plotW;
                dl.AddLine(new Vector2(mx, pos.y + padTop), new Vector2(mx, pos.y + padTop + plotH),
                    MsrImGuiStyle.WithAlpha(MsrImGuiStyle.AccentCyan, 0.65f), 1f);

                for (int s = 0; s < series.Length; s++)
                {
                    MsrRingSeries data = series[s].Data;
                    if (data == null || data.Count < 2) continue;
                    int idx = Mathf.Clamp(Mathf.RoundToInt(scrubT * (data.Count - 1)), 0, data.Count - 1);
                    Vector2 pt = PointForSample(pos, padL, padTop, plotW, plotH, idx, data.Count, data[idx], lo, span);
                    dl.AddCircleFilled(pt, 3.6f, MsrImGuiStyle.ToU32(series[s].Color), 10);
                    dl.AddCircle(pt, 5.2f, MsrImGuiStyle.WithAlpha(MsrImGuiStyle.TextPrimary, 0.8f), 10, 1.2f);
                }
            }

            // Render fixed header strip above plot: swaps live latest values -> scrubbed values without any floating popup
            if (hasTitle)
            {
                float hx = outerPos.x;
                float hy = outerPos.y;
                float hMaxX = outerPos.x + w;
                dl.AddText(new Vector2(hx, hy), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary), title);
                hx += ImGui.CalcTextSize(title).x + 12f;

                if (scrubActive && hx + 54f < hMaxX)
                {
                    const string scrubTag = "SCRUB";
                    float tagW = ImGui.CalcTextSize(scrubTag).x + 10f;
                    dl.AddRectFilled(
                        new Vector2(hx, hy - 1f),
                        new Vector2(hx + tagW, hy + lineH + 1f),
                        MsrImGuiStyle.WithAlpha(MsrImGuiStyle.AccentCyan, 0.22f), 3f);
                    dl.AddText(new Vector2(hx + 5f, hy), MsrImGuiStyle.ToU32(MsrImGuiStyle.AccentCyan), scrubTag);
                    hx += tagW + 8f;
                }

                if (series != null && series.Length > 0)
                {
                    for (int s = 0; s < series.Length; s++)
                    {
                        MsrRingSeries data = series[s].Data;
                        if (data == null) continue;
                        string valTxt;
                        if (data.Count == 0)
                        {
                            valTxt = $"{series[s].Label}: —";
                        }
                        else if (scrubActive)
                        {
                            int idx = Mathf.Clamp(Mathf.RoundToInt(scrubT * (data.Count - 1)), 0, data.Count - 1);
                            valTxt = $"{series[s].Label}: {data[idx].ToString(tipFmt)}{unitSuffix}";
                        }
                        else
                        {
                            valTxt = $"{series[s].Label}: {data.Latest.ToString(fmt)}{unitSuffix}";
                        }

                        float rem = hMaxX - hx;
                        if (rem < 36f) break;
                        string fit = MsrImGuiWidgets.TruncateToWidth(valTxt, rem);
                        dl.AddText(new Vector2(hx, hy), MsrImGuiStyle.ToU32(series[s].Color), fit);
                        hx += ImGui.CalcTextSize(fit).x + 12f;
                    }
                }
            }

            ImGui.PopID();
        }

        private static void ResolveBounds(float minY, float maxY, MsrRingSeries series, out float lo, out float hi)
        {
            lo = float.IsNaN(minY) ? series.Min : minY;
            hi = float.IsNaN(maxY) ? series.Max : maxY;
            if (hi - lo < 1e-4f)
            {
                lo -= 0.5f;
                hi += 0.5f;
            }
        }

        private static Vector2 PointForSample(
            Vector2 origin,
            float padX,
            float padY,
            float plotW,
            float plotH,
            int index,
            int count,
            float val,
            float lo,
            float span)
        {
            float tx = count > 1 ? (float)index / (count - 1) : 1f;
            float ty = Mathf.Clamp01((val - lo) / span);
            return new Vector2(
                origin.x + padX + tx * plotW,
                origin.y + padY + (1f - ty) * plotH);
        }
    }
}
