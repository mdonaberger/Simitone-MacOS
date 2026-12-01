using System;

namespace Simitone.Client
{
    /// <summary>
    /// Anti-aliasing level for lot worlds, surfaced in the macOS menu bar.
    ///
    /// Held here rather than in config.ini because a world reads WorldConfig.AA once when it is created,
    /// and the menu is usually used on the neighbourhood screen, which has no world yet.
    ///
    /// The levels map onto the engine's existing AA switch, so no shader content is required:
    /// 0 = off, 1 = 4x multisampling, 2 = 2x supersampling (render 2x, box-downsample with SSAA).
    /// </summary>
    public static class UpscaleSettings
    {
        private static int? _aa;
        private static int _defaultAA;

        public static event Action<int> Changed;

        public static int AA
        {
            get { return _aa ?? _defaultAA; }
            set
            {
                if (AA == value) return;
                _aa = value;
                Changed?.Invoke(value);
                MacMenu.SetChecked(value);
            }
        }

        public static void SetDefault(int aa)
        {
            _defaultAA = aa;
        }

        public static string Label(int aa)
        {
            switch (aa)
            {
                case 0: return "Off (hard edges)";
                case 1: return "Multisample 4x (MSAA)";
                case 2: return "Supersample 2x (SSAA)";
                default: return "Anti-aliasing " + aa;
            }
        }
    }
}
