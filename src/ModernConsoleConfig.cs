using ModTheDice.Config;

namespace ModernConsole
{
    /// <summary>
    /// Declarative configuration auto-discovered by ModTheDice and editable inside F8 -> [Config].
    /// </summary>
    public sealed class ModernConsoleConfig : ModConfig
    {
        [ConfigToggle("Also Toggle With BackQuote (` / ~)", Description = "Allow toggling the terminal with the backquote/tilde key in addition to F9.", Order = 1)]
        public bool EnableBackquoteHotkey { get; set; } = true;

        [ConfigToggle("Enable Ghost Suggestions", Description = "Show Fish/Zsh-style inline dim completion hint; press Right Arrow at end of line to accept.", Order = 2)]
        public bool EnableGhostSuggestions { get; set; } = true;

        [ConfigToggle("Persist Command History", Description = "Save and restore command history across sessions.", Order = 3)]
        public bool PersistHistory { get; set; } = true;

        [ConfigDropdown("Monospace Font", "Auto", "Cascadia Mono", "JetBrains Mono", "Sarasa Mono SC", "Consolas", "Courier New", Description = "Primary monospace font (CJK/Unicode fallback fonts are always appended automatically).", Order = 4)]
        public string PreferredFont { get; set; } = "Auto";

        [ConfigInt("Font Size", 11, 24, Description = "Terminal font size in pixels.", Order = 5)]
        public int FontSize { get; set; } = 14;

        [ConfigInt("Max Autocomplete Suggestions", 3, 20, Description = "Maximum visible items in the Tab completion popup.", Order = 6)]
        public int MaxSuggestions { get; set; } = 8;

        [ConfigInt("Max History Entries", 20, 1000, Description = "Maximum number of commands kept in history.", Order = 7)]
        public int MaxHistory { get; set; } = 200;

        [ConfigSlider("Background Opacity", 0.55f, 1.0f, Description = "Opacity of the terminal background.", Order = 8)]
        public float BackgroundOpacity { get; set; } = 0.94f;
    }
}
