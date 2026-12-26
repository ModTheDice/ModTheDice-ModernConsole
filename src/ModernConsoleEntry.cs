using ModTheDice.Config;
using ModTheDice.Modding;
using ModTheDice.UI;
using UnityEngine;

namespace ModernConsole
{
    [ModInitializer("Initialize")]
    public static class ModernConsoleEntry
    {
        public static ModernTerminalUI? Terminal { get; private set; }
        public static ModContext? Context { get; private set; }

        public static void Initialize(ModContext ctx)
        {
            Context = ctx;
            var cfg = ModConfigRegistry.Get<ModernConsoleConfig>(ctx.ModId)
                      ?? ModConfigRegistry.Register<ModernConsoleConfig>(ctx.ModId);

            // Hand off F9 console rendering from Core's basic console to ModernConsole
            ModOverlayUI.ExternalConsoleActive = true;

            var host = new GameObject("ModTheDice_ModernConsoleHost");
            Object.DontDestroyOnLoad(host);
            host.hideFlags = HideFlags.HideAndDontSave;
            Terminal = host.AddComponent<ModernTerminalUI>();
            Terminal.Initialize(ctx, cfg);

            ModOverlayUI.OnOpenConsoleRequested = () => Terminal?.Open();

            ctx.Log.Info("ModernConsole active! Press F9 or ` (~) to open modern terminal.");
        }
    }
}
