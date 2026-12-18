using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Assets.Scripts;
using Assets.Scripts.Inventory;
using ModularServerRack.Simulation;
using UnityEngine;

[assembly: InternalsVisibleTo("UiPreview")]

namespace ModularServerRack.UI
{
    /// <summary>
    /// Minimal runtime hook layer allowing standalone offline UI tools (<c>tools/UiPreview</c>)
    /// to render the exact production Datacenter Console without Unity Player InternalCalls.
    /// In Stationeers every provider stays null and delegates straight to Unity/Stationeers APIs.
    /// </summary>
    internal static class MsrUiRuntime
    {
        internal static bool IsPreviewMode;
        internal static Func<float> UnscaledTimeProvider;
        internal static Func<int> FrameCountProvider;
        internal static Func<bool> CursorVisibleProvider;
        internal static Func<int> ScreenWidthProvider;
        internal static Func<int> ScreenHeightProvider;
        internal static Func<bool> IsCreativeProvider;
        internal static Func<List<MsrCarriedCreditCard>> CarriedCreditCardsProvider;
        internal static Action<string> OnPreviewControlAction;
        internal static Action<Exception> ExceptionLogger;
        /// <summary>UiPreview audit hook: receives (original, fitted) whenever TruncateToWidth cuts text. Null in-game.</summary>
        internal static Action<string, string> OnTextTruncated;

        public static float UnscaledTime => UnscaledTimeProvider != null ? UnscaledTimeProvider() : UnityUnscaledTime();
        public static int FrameCount => FrameCountProvider != null ? FrameCountProvider() : UnityFrameCount();
        public static bool CursorVisible => CursorVisibleProvider != null ? CursorVisibleProvider() : UnityCursorVisible();
        public static int ScreenWidth => ScreenWidthProvider != null ? ScreenWidthProvider() : UnityScreenWidth();
        public static int ScreenHeight => ScreenHeightProvider != null ? ScreenHeightProvider() : UnityScreenHeight();
        public static bool IsCreative => IsCreativeProvider != null ? IsCreativeProvider() : StationeersIsCreative();

        public static List<MsrCarriedCreditCard> GetCarriedCreditCards()
        {
            if (CarriedCreditCardsProvider != null)
                return CarriedCreditCardsProvider() ?? new List<MsrCarriedCreditCard>(0);
            return StationeersScanCarriedCards();
        }

        public static void LogException(Exception ex)
        {
            if (ex == null) return;
            if (ExceptionLogger != null)
                ExceptionLogger(ex);
            else
                UnityLogException(ex);
        }

        // Isolate UnityEngine/Stationeers ECall methods in NoInlining helpers so the CLR JIT
        // never attempts to verify/inline InternalCalls when running in offline UiPreview mode.
        [MethodImpl(MethodImplOptions.NoInlining)] private static float UnityUnscaledTime() => Time.unscaledTime;
        [MethodImpl(MethodImplOptions.NoInlining)] private static int UnityFrameCount() => Time.frameCount;
        [MethodImpl(MethodImplOptions.NoInlining)] private static bool UnityCursorVisible() => Cursor.visible;
        [MethodImpl(MethodImplOptions.NoInlining)] private static int UnityScreenWidth() => Screen.width;
        [MethodImpl(MethodImplOptions.NoInlining)] private static int UnityScreenHeight() => Screen.height;
        [MethodImpl(MethodImplOptions.NoInlining)] private static bool StationeersIsCreative() => WorldManager.IsCreative();
        [MethodImpl(MethodImplOptions.NoInlining)] private static List<MsrCarriedCreditCard> StationeersScanCarriedCards() =>
            MsrCreditCardPayout.ScanCarriedCards(InventoryManager.ParentHuman);
        [MethodImpl(MethodImplOptions.NoInlining)] private static void UnityLogException(Exception ex) => Debug.LogException(ex);
    }
}
