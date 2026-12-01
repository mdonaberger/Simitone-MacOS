using System;
using System.Runtime.InteropServices;

namespace Simitone.Client
{
    /// <summary>
    /// The chosen upscaling filter, surfaced in the macOS menu bar.
    /// </summary>
    public static class UpscalePreference
    {
        private static UpscaleMode _mode = UpscaleMode.Nearest;

        public static event Action<UpscaleMode> Changed;

        public static UpscaleMode Mode
        {
            get { return _mode; }
            set
            {
                if (_mode == value) return;
                _mode = value;
                Changed?.Invoke(value);
                MacMenu.SetChecked(value);
            }
        }
    }

    /// <summary>
    /// A macOS menu bar (application menu plus an "Upscaling" menu) for a game that has none of its
    /// own, built with AppKit directly: Eto would mean a second UI toolkit fighting SDL over
    /// NSApplication, and the menu has to live outside the SDL window regardless.
    ///
    /// Menu items target a small Objective-C class registered at runtime; its action method forwards
    /// the selected item's tag to <see cref="UpscalePreference"/>.
    ///
    /// AppKit is loaded with dlopen first: objc_getClass returns null if the framework has not been
    /// loaded into this process yet.
    /// </summary>
    public static class MacMenu
    {
        private const string AppKitPath = "/System/Library/Frameworks/AppKit.framework/AppKit";
        private const string ObjCPath = "/usr/lib/libobjc.A.dylib";

        private const string HandlerClassName = "SimitoneMenuHandler";
        private const string ActionSelector = "applyUpscale:";

        [DllImport("libdl.dylib", EntryPoint = "dlopen")]
        private static extern IntPtr Dlopen(string path, int mode);

        [DllImport(ObjCPath, EntryPoint = "objc_getClass")]
        private static extern IntPtr GetClass(string name);

        [DllImport(ObjCPath, EntryPoint = "objc_allocateClassPair")]
        private static extern IntPtr AllocateClassPair(IntPtr superclass, string name, IntPtr extraBytes);

        [DllImport(ObjCPath, EntryPoint = "objc_registerClassPair")]
        private static extern void RegisterClassPair(IntPtr cls);

        [DllImport(ObjCPath, EntryPoint = "class_addMethod")]
        private static extern bool ClassAddMethod(IntPtr cls, IntPtr selector, IntPtr imp, string types);

        [DllImport(ObjCPath, EntryPoint = "sel_registerName")]
        private static extern IntPtr Sel(string name);

        [DllImport(AppKitPath, EntryPoint = "objc_msgSend", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr Send(IntPtr receiver, IntPtr selector);

        [DllImport(AppKitPath, EntryPoint = "objc_msgSend", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr Send1(IntPtr receiver, IntPtr selector, IntPtr arg);

        [DllImport(AppKitPath, EntryPoint = "objc_msgSend", CallingConvention = CallingConvention.Cdecl)]
        private static extern void Send1Void(IntPtr receiver, IntPtr selector, IntPtr arg);

        [DllImport(AppKitPath, EntryPoint = "objc_msgSend", CallingConvention = CallingConvention.Cdecl)]
        private static extern void SendLong(IntPtr receiver, IntPtr selector, long value);

        [DllImport(AppKitPath, EntryPoint = "objc_msgSend", CallingConvention = CallingConvention.Cdecl)]
        private static extern long SendGetLong(IntPtr receiver, IntPtr selector);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void MenuAction(IntPtr self, IntPtr cmd, IntPtr sender);

        // Held in a field: the ObjC runtime keeps the function pointer for the life of the process.
        private static readonly MenuAction ActionThunk = OnMenuAction;

        private static IntPtr[] Items;
        private static IntPtr Handler;
        private static bool Installed;

        public static void Install()
        {
            if (Installed) return;
            if (Environment.OSVersion.Platform != PlatformID.MacOSX &&
                Environment.OSVersion.Platform != PlatformID.Unix) return;

            try
            {
                Dlopen(AppKitPath, 2 /* RTLD_NOW */);

                var app = Send(GetClass("NSApplication"), Sel("sharedApplication"));
                if (app == IntPtr.Zero) return;

                Handler = MakeHandler();

                var mainMenu = NewMenu();
                var appItem = NewItem("Simitone");
                var appMenu = NewMenu();
                var quit = NewItem("Quit Simitone");
                Send1Void(quit, Sel("setAction:"), Sel("terminate:"));
                Send1Void(appMenu, Sel("addItem:"), quit);
                Send1Void(appItem, Sel("setSubmenu:"), appMenu);
                Send1Void(mainMenu, Sel("addItem:"), appItem);

                var upItem = NewItem("Upscaling");
                var upMenu = NewMenu();
                var modes = (UpscaleMode[])Enum.GetValues(typeof(UpscaleMode));
                Items = new IntPtr[modes.Length];
                for (int i = 0; i < modes.Length; i++)
                {
                    var item = NewItem(Label(modes[i]));
                    SendLong(item, Sel("setTag:"), (int)modes[i]);
                    Send1Void(item, Sel("setTarget:"), Handler);
                    Send1Void(item, Sel("setAction:"), Sel(ActionSelector));
                    SendLong(item, Sel("setState:"), (long)(modes[i] == UpscalePreference.Mode ? 1 : 0));
                    Send1Void(upMenu, Sel("addItem:"), item);
                    Items[i] = item;
                }
                Send1Void(upItem, Sel("setSubmenu:"), upMenu);
                Send1Void(mainMenu, Sel("addItem:"), upItem);

                Send1Void(app, Sel("setMainMenu:"), mainMenu);
                Installed = true;
            }
            catch (Exception ex)
            {
                Console.WriteLine("Menu bar unavailable: " + ex.Message);
            }
        }

        public static void SetChecked(UpscaleMode mode)
        {
            if (Items == null) return;
            for (int i = 0; i < Items.Length; i++)
            {
                if (Items[i] == IntPtr.Zero) continue;
                SendLong(Items[i], Sel("setState:"), (long)(i == (int)mode ? 1 : 0));
            }
        }

        public static string Label(UpscaleMode mode)
        {
            switch (mode)
            {
                case UpscaleMode.Nearest: return "Nearest neighbour";
                case UpscaleMode.Bilinear: return "Bilinear";
                default: return mode.ToString();
            }
        }

        private static void OnMenuAction(IntPtr self, IntPtr cmd, IntPtr sender)
        {
            try
            {
                var tag = SendGetLong(sender, Sel("tag"));
                if (Enum.IsDefined(typeof(UpscaleMode), (int)tag))
                    UpscalePreference.Mode = (UpscaleMode)tag;
            }
            catch (Exception ex)
            {
                Console.WriteLine("Upscale menu action failed: " + ex.Message);
            }
        }

        /// <summary>
        /// Builds the ObjC object whose method receives the menu selection. NSMenuItem initWithTitle:
        /// and NSMenu initWithTitle: both fault in this process, so objects are created with plain
        /// alloc/init and configured with setters instead.
        /// </summary>
        private static IntPtr MakeHandler()
        {
            var cls = AllocateClassPair(GetClass("NSObject"), HandlerClassName, IntPtr.Zero);
            if (cls == IntPtr.Zero) cls = GetClass(HandlerClassName);
            if (cls == IntPtr.Zero) return IntPtr.Zero;

            ClassAddMethod(cls, Sel(ActionSelector), Marshal.GetFunctionPointerForDelegate(ActionThunk), "v@:@");
            RegisterClassPair(cls);

            return Send(Send(cls, Sel("alloc")), Sel("init"));
        }

        private static IntPtr NewMenu()
        {
            return Send(Send(GetClass("NSMenu"), Sel("alloc")), Sel("init"));
        }

        private static IntPtr NewItem(string title)
        {
            var item = Send(Send(GetClass("NSMenuItem"), Sel("alloc")), Sel("init"));
            Send1Void(item, Sel("setTitle:"), NSString(title));
            return item;
        }

        private static IntPtr NSString(string value)
        {
            var utf8 = Marshal.StringToCoTaskMemUTF8(value);
            try
            {
                return Send1(GetClass("NSString"), Sel("stringWithUTF8String:"), utf8);
            }
            finally
            {
                Marshal.FreeCoTaskMem(utf8);
            }
        }
    }
}
