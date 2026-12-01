using System;
using System.Runtime.InteropServices;

namespace Simitone.Client
{
    /// <summary>
    /// macOS menu bar (application menu plus an "Upscaling" menu) for a game that has none of its own.
    ///
    /// Built with AppKit directly: Eto would mean a second UI toolkit competing with SDL over
    /// NSApplication. Two details are load-bearing, both learned from crashes here:
    ///  - AppKit must be dlopen'd first, or objc_getClass returns null and the sends fault.
    ///  - NSMenu/NSMenuItem initWithTitle: and NSMenu setTitle: fault in this process, so objects are
    ///    created with alloc/init and configured through setters.
    /// Items target an Objective-C class registered at runtime; its action forwards the item's tag.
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

        private static readonly MenuAction ActionThunk = OnMenuAction;
        private static readonly int[] Modes = { 0, 1, 2 };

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
                Items = new IntPtr[Modes.Length];
                for (int i = 0; i < Modes.Length; i++)
                {
                    var item = NewItem(UpscaleSettings.Label(Modes[i]));
                    SendLong(item, Sel("setTag:"), Modes[i]);
                    Send1Void(item, Sel("setTarget:"), Handler);
                    Send1Void(item, Sel("setAction:"), Sel(ActionSelector));
                    SendLong(item, Sel("setState:"), (long)(Modes[i] == UpscaleSettings.AA ? 1 : 0));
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

        public static void SetChecked(int aa)
        {
            if (Items == null) return;
            for (int i = 0; i < Items.Length; i++)
            {
                if (Items[i] == IntPtr.Zero) continue;
                SendLong(Items[i], Sel("setState:"), (long)(Modes[i] == aa ? 1 : 0));
            }
        }

        private static void OnMenuAction(IntPtr self, IntPtr cmd, IntPtr sender)
        {
            try { UpscaleSettings.AA = (int)SendGetLong(sender, Sel("tag")); }
            catch (Exception ex) { Console.WriteLine("Upscale menu action failed: " + ex.Message); }
        }

        private static IntPtr MakeHandler()
        {
            var cls = AllocateClassPair(GetClass("NSObject"), HandlerClassName, IntPtr.Zero);
            if (cls == IntPtr.Zero) cls = GetClass(HandlerClassName);
            if (cls == IntPtr.Zero) return IntPtr.Zero;

            ClassAddMethod(cls, Sel(ActionSelector), Marshal.GetFunctionPointerForDelegate(ActionThunk), "v@:@");
            RegisterClassPair(cls);

            return Send(Send(cls, Sel("alloc")), Sel("init"));
        }

        private static IntPtr NewMenu() => Send(Send(GetClass("NSMenu"), Sel("alloc")), Sel("init"));

        private static IntPtr NewItem(string title)
        {
            var item = Send(Send(GetClass("NSMenuItem"), Sel("alloc")), Sel("init"));
            Send1Void(item, Sel("setTitle:"), NSString(title));
            return item;
        }

        private static IntPtr NSString(string value)
        {
            var utf8 = Marshal.StringToCoTaskMemUTF8(value);
            try { return Send1(GetClass("NSString"), Sel("stringWithUTF8String:"), utf8); }
            finally { Marshal.FreeCoTaskMem(utf8); }
        }
    }
}
