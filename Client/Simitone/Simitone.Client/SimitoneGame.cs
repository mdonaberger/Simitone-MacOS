/*
This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
If a copy of the MPL was not distributed with this file, You can obtain one at
http://mozilla.org/MPL/2.0/.
*/

using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System.Threading;
using FSO.Common.Rendering.Framework;
using FSO.LotView;
using FSO.HIT;
using FSO.Client.UI;
using FSO.Client.GameContent;
using FSO.Common.Utils;
using FSO.Common;
using Microsoft.Xna.Framework.Audio;
using FSO.HIT.Model;
using FSO.Client;
using FSO.Files;
using FSO.SimAntics;
using MSDFData;
using FSO.LotView.Model;
using Simitone.Client.UI.Panels;
using System.IO;
using Simitone.Client.Utils;

namespace Simitone.Client
{
    /// <summary>
    /// This is the main type for your game
    /// </summary>
    public class SimitoneGame : FSO.Common.Rendering.Framework.Game
    {
        public UILayer uiLayer;
        public _3DLayer SceneMgr;
        private bool HasUpdated;

        public SimitoneGame() : base()
        {
            GameFacade.Game = this;
            GameThread.Game = Thread.CurrentThread;
            if (GameFacade.DirectX) TimedReferenceController.SetMode(CacheType.PERMANENT);
            Content.RootDirectory = FSOEnvironment.GFXContentDir;

            TargetElapsedTime = new TimeSpan(10000000 / GlobalSettings.Default.TargetRefreshRate);
            FSOEnvironment.RefreshRate = GlobalSettings.Default.TargetRefreshRate;
            FSOEnvironment.TexCompress = false;
            UILotControl.ShowSimanticsExceptions = !FSOEnvironment.Args.Contains("nosimantics-exc");

            // High-density displays: lay the UI out on a canvas of twice the window's point size and
            // draw it at half scale into the same backbuffer. Every element (and every mouse
            // coordinate, via the existing DPIScaleFactor divisions) then lands at half its previous
            // on-screen size, while vector text keeps its resolution instead of being upscaled.
            FSOEnvironment.RenderScaleFactor = DetectPixelScale();
            FSOEnvironment.DPIScaleFactor = 1f;

            if (!FSOEnvironment.SoftwareKeyboard)
            {
                Graphics.SynchronizeWithVerticalRetrace = true;
                Graphics.PreferredBackBufferWidth = (int)GlobalSettings.Default.GraphicsWidth;
                Graphics.PreferredBackBufferHeight = (int)GlobalSettings.Default.GraphicsHeight;
                Graphics.HardwareModeSwitch = false;
                Graphics.ApplyChanges();
            }

            this.Window.AllowUserResizing = true;
            this.Window.ClientSizeChanged += new EventHandler<EventArgs>(Window_ClientSizeChanged);

            Thread.CurrentThread.Name = "Game";

            // Set window icon early for Linux/macOS (Windows uses Icon.ico from project settings)
            // This needs to happen before the window is shown for some window managers
            if (GameFacade.Linux)
            {
                SetWindowIcon();
            }
        }

        bool newChange = false;
        void Window_ClientSizeChanged(object sender, EventArgs e)
        {
            if (newChange || !GlobalSettings.Default.Windowed) return;
            if (Window.ClientBounds.Width == 0 || Window.ClientBounds.Height == 0) return;
            newChange = true;
            var width = Math.Max(1, Window.ClientBounds.Width);
            var height = Math.Max(1, Window.ClientBounds.Height);
            Graphics.PreferredBackBufferWidth = width;
            Graphics.PreferredBackBufferHeight = height;
            Graphics.ApplyChanges();

            GlobalSettings.Default.GraphicsWidth = width;
            GlobalSettings.Default.GraphicsHeight = height;

            // Layout canvas: one UI unit covers UIScale window pixels. DPIScaleFactor converts pointer to
            // world coordinates and is 1 on the desktop build, so dividing by it collapsed the canvas to
            // the window size on every resize and left the world drawn at the wrong scale.
            var uiScale = FSOEnvironment.UIScale > 0 ? FSOEnvironment.UIScale : 1f;
            var canvasWidth = (int)Math.Round(width / uiScale);
            var canvasHeight = (int)Math.Round(height / uiScale);

            newChange = false;

            // The world draws through its own offscreen buffers, sized from the viewport; rebuild them
            // here as well as from the UI screen, or the scene keeps its old size after a resize and
            // covers only part of the window.
            FSO.Common.Utils.PPXDepthEngine.InitScreenTargets();

            if (uiLayer?.CurrentUIScreen == null) return;

            uiLayer.SpriteBatch.ResizeBuffer(GlobalSettings.Default.GraphicsWidth, GlobalSettings.Default.GraphicsHeight);
            GlobalSettings.Default.GraphicsWidth = canvasWidth;
            GlobalSettings.Default.GraphicsHeight = canvasHeight;
            uiLayer.CurrentUIScreen.GameResized();
        }

        [System.Runtime.InteropServices.DllImport("/System/Library/Frameworks/AppKit.framework/AppKit",
            EntryPoint = "objc_msgSend")]
        private static extern IntPtr ObjCMsgSend(IntPtr receiver, IntPtr selector);

        // objc_msgSend returns a double in the XMM registers; a separate signature is required.
        [System.Runtime.InteropServices.DllImport("/System/Library/Frameworks/AppKit.framework/AppKit",
            EntryPoint = "objc_msgSend")]
        private static extern double ObjCMsgSendDouble(IntPtr receiver, IntPtr selector);

        [System.Runtime.InteropServices.DllImport("/System/Library/Frameworks/AppKit.framework/AppKit",
            EntryPoint = "objc_getClass")]
        private static extern IntPtr ObjCGetClass(string name);

        [System.Runtime.InteropServices.DllImport("/System/Library/Frameworks/AppKit.framework/AppKit",
            EntryPoint = "sel_registerName")]
        private static extern IntPtr SelRegisterName(string name);

        /// <summary>Backing scale of the main display (2.0 on Retina, 1.0 otherwise).</summary>
        private static double NSScreenMainScale()
        {
            var screenClass = ObjCGetClass("NSScreen");
            if (screenClass == IntPtr.Zero) return 1.0;
            var screen = ObjCMsgSend(screenClass, SelRegisterName("mainScreen"));
            if (screen == IntPtr.Zero) return 1.0;
            return ObjCMsgSendDouble(screen, SelRegisterName("backingScaleFactor"));
        }

        /// <summary>
        /// UI units per window point on a high-density display. 0.5 renders the UI at twice the window's
        /// resolution (half the old on-screen size, sharp text); the extra factor below makes the
        /// elements a little larger than that bare half-size for comfortable clicking.
        /// </summary>
        private const float RetinaUIScale = 0.575f;

        /// <summary>
        /// Device pixels per window point on this display (2 on Retina, 1 otherwise).
        /// </summary>
        private float DetectPixelScale()
        {
            try
            {
                if (NSScreenMainScale() >= 1.5) return 2f;
            }
            catch
            {
                // not on macOS
            }
            return 1f;
        }

        /// <summary>
        /// Allows the game to perform any initialization it needs to before starting to run.
        /// This is where it can query for any required services and load any non-graphic
        /// related content.  Calling base.Initialize will enumerate through any components
        /// and initialize them as well.
        /// </summary>
        protected override void Initialize()
        {
            GameScreen.MainWindow = Window;
            MouseInputPump.Poll();
            var settings = GlobalSettings.Default;
            if (FSOEnvironment.RenderScaleFactor > 1f)
            {
                // Window stays in points; the UI is laid out on a larger canvas and drawn down onto it.
                // A scale below 1 makes elements smaller and sharper than the old 1:1 layout, and the
                // canvas is sized so the whole layout still maps exactly onto the window.
                var uiScale = RetinaUIScale;
                settings.GraphicsWidth = (int)Math.Round(GraphicsDevice.Viewport.Width / uiScale);
                settings.GraphicsHeight = (int)Math.Round(GraphicsDevice.Viewport.Height / uiScale);

                // The UI is laid out on this larger canvas and drawn at this scale, but window
                // coordinates still map 1:1 onto world coordinates: DPIScaleFactor must stay 1 or
                // picking divides the pointer and it drifts away from the cursor.
                FSOEnvironment.UIScale = uiScale;
                FSOEnvironment.DPIScaleFactor = 1f;
            }
            else if (FSOEnvironment.DPIScaleFactor != 1 || FSOEnvironment.SoftwareDepth)
            {
                settings.GraphicsWidth = (int)(GraphicsDevice.Viewport.Width / FSOEnvironment.DPIScaleFactor);
                settings.GraphicsHeight = (int)(GraphicsDevice.Viewport.Height / FSOEnvironment.DPIScaleFactor);
            }

            var initialMode = (GlobalGraphicsMode)settings.GlobalGraphicsMode;
            if (FSOEnvironment.Enable3D)
            {
                if (initialMode == GlobalGraphicsMode.Full2D) initialMode = GlobalGraphicsMode.Full3D;
            }
            else
            {
                initialMode = GlobalGraphicsMode.Full2D;
            }
            GraphicsModeControl.ChangeMode(initialMode);
            GraphicsModeControl.ModeChanged += SaveGraphicsModePreference;

            FSO.LotView.WorldConfig.Current = new FSO.LotView.WorldConfig()
            {
                LightingMode = settings.LightingMode,
                SmoothZoom = settings.SmoothZoom,
                SurroundingLots = settings.SurroundingLotMode,
                AA = settings.AntiAlias,
                Directional = settings.DirectionalLight3D,
                Complex = settings.ComplexShaders,
                EnableTransitions = settings.EnableTransitions
            };

            OperatingSystem os = Environment.OSVersion;
            PlatformID pid = os.Platform;
            GameFacade.Linux = (pid == PlatformID.MacOSX || pid == PlatformID.Unix);

            FSO.Content.Content.Target = FSO.Content.FSOEngineMode.TS1;
            FSO.Content.Content.TS1HybridBasePath = GlobalSettings.Default.TS1HybridPath;
            if (FSOEnvironment.Enable3D) FSO.Files.RC.DGRP3DMesh.InitRCWorkers();
            //FSO.Content.Content.Init(GlobalSettings.Default.StartupPath, GraphicsDevice);
            FSO.SimAntics.VMAvatar.MissingIconProvider = Simitone.Client.UI.Model.UIIconCache.GetObject;
            
            // Initialize Free Will setting from config
            VM.FreeWillEnabled = GlobalSettings.Default.TS1FreeWill;
            
            base.Initialize();

            GameFacade.GameThread = Thread.CurrentThread;

            SceneMgr = new _3DLayer();
            SceneMgr.Initialize(GraphicsDevice);

            GameFacade.Scenes = SceneMgr;
            GameFacade.GraphicsDevice = GraphicsDevice;
            GameFacade.GraphicsDeviceManager = Graphics;
            GameFacade.Cursor = new CursorManager(GraphicsDevice);
            if (!GameFacade.Linux)
            {
                CurLoader.BmpLoaderFunc = ImageLoader.BaseFunction;
                GameFacade.Cursor.Init(GlobalSettings.Default.TS1HybridPath, true);
                SimitoneCursors.Init(GraphicsDevice);
            }

            /** Init any computed values **/
            GameFacade.Init();

            //init audio now
            HITVM.Init();
            var hit = HITVM.Get();
            hit.SetMasterVolume(HITVolumeGroup.FX, GlobalSettings.Default.FXVolume / 10f);
            hit.SetMasterVolume(HITVolumeGroup.MUSIC, GlobalSettings.Default.MusicVolume / 10f);
            hit.SetMasterVolume(HITVolumeGroup.VOX, GlobalSettings.Default.VoxVolume / 10f);
            hit.SetMasterVolume(HITVolumeGroup.AMBIENCE, GlobalSettings.Default.AmbienceVolume / 10f);

            ContentStrings.TS1 = true;
            GameFacade.Strings = new ContentStrings();

            GraphicsDevice.RasterizerState = new RasterizerState() { CullMode = CullMode.None };

            try
            {
                var audioTest = new SoundEffect(new byte[2], 44100, AudioChannels.Mono); //initialises XAudio.
                audioTest.CreateInstance().Play();
            }
            catch (Exception e)
            {
                //MessageBox.Show("Failed to initialize audio: \r\n\r\n" + e.StackTrace);
            }

            this.IsFixedTimeStep = true;

            WorldContent.Init(this.Services, Content.RootDirectory);

            base.Screen.Layers.Add(SceneMgr);
            base.Screen.Layers.Add(uiLayer);

            UpscaleSettings.SetDefault(FSO.LotView.WorldConfig.Current.AA);
            MacMenu.Install();
            UpscaleSettings.Changed += ApplyUpscale;
            GameFacade.LastUpdateState = base.Screen.State;

            // Try setting icon again after full initialization (for window managers that need it)
            if (GameFacade.Linux)
            {
                SetWindowIcon();
            }

            if (!GlobalSettings.Default.Windowed && !GameFacade.GraphicsDeviceManager.IsFullScreen)
            {
                GameFacade.GraphicsDeviceManager.ToggleFullScreen();
            }
        }

        private void SaveGraphicsModePreference(GlobalGraphicsMode obj)
        {
            GlobalSettings.Default.GlobalGraphicsMode = (int)obj;
            GlobalSettings.Default.Save();
        }

        /// <summary>
        /// Run this instance with GameRunBehavior forced as Synchronous.
        /// </summary>
        public new void Run()
        {
            Run(GameRunBehavior.Synchronous);
        }

        /// <summary>
        /// Only used on desktop targets. Use extensive reflection to AVOID linking on iOS!
        /// </summary>
        void AddTextInput()
        {
            this.Window.GetType().GetEvent("TextInput").AddEventHandler(this.Window, (EventHandler<TextInputEventArgs>)GameScreen.TextInput);
        }

        void RegainFocus(object sender, EventArgs e)
        {
            GameFacade.Focus = true;
        }

        void LostFocus(object sender, EventArgs e)
        {
            GameFacade.Focus = false;
        }

        /// <summary>
        /// Sets the window icon for Linux/macOS platforms.
        /// Attempts to load Icon.bmp from multiple locations.
        /// </summary>
        void SetWindowIcon()
        {
            try
            {
                // Get window handle using reflection (MonoGame DesktopGL)
                var handleProperty = this.Window.GetType().GetProperty("Handle");
                if (handleProperty == null)
                {
                    Console.WriteLine("Warning: Could not get window handle for icon");
                    return;
                }

                var windowHandle = (IntPtr)handleProperty.GetValue(this.Window);
                if (windowHandle == IntPtr.Zero)
                {
                    Console.WriteLine("Warning: Window handle is null");
                    return;
                }

                // Try to find Icon.bmp in common locations
                string iconPath = null;
                var possiblePaths = new[]
                {
                    "Icon.bmp",                    // Current directory
                    "Resources/Icon.bmp",          // Resources subdirectory
                    "../Icon.bmp",                 // Parent directory
                    "../Resources/Icon.bmp",       // Parent Resources subdirectory
                    "../../Icon.bmp",              // Two levels up
                    "../../../Icon.bmp",           // Three levels up
                    Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Icon.bmp"),
                    Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Resources", "Icon.bmp")
                };

                foreach (var path in possiblePaths)
                {
                    if (File.Exists(path))
                    {
                        iconPath = path;
                        break;
                    }
                }

                if (iconPath != null)
                {
                    Simitone.Client.Utils.IconLoader.SetWindowIcon(windowHandle, iconPath);
                }
                else
                {
                    Console.WriteLine("Warning: Icon.bmp not found in any expected location");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Warning: Failed to set window icon: {ex.Message}");
            }
        }

        /// <summary>
        /// LoadContent will be called once per game and is the place to load
        /// all of your content.
        /// </summary>
        protected override void LoadContent()
        {
            Effect vitaboyEffect = null;
            try
            {
                GameFacade.MainFont = new FSO.Client.UI.Framework.Font();
                //GameFacade.MainFont.AddSize(12, Content.Load<SpriteFont>("Fonts/Mobile_15px"));
                //GameFacade.MainFont.AddSize(15, Content.Load<SpriteFont>("Fonts/Mobile_20px"));
                //GameFacade.MainFont.AddSize(19, Content.Load<SpriteFont>("Fonts/Mobile_25px"));
                //GameFacade.MainFont.AddSize(37, Content.Load<SpriteFont>("Fonts/Mobile_50px"));

                GameFacade.EdithFont = new FSO.Client.UI.Framework.Font();
                //GameFacade.EdithFont.AddSize(12, Content.Load<SpriteFont>("Fonts/Trebuchet_12px"));
                //GameFacade.EdithFont.AddSize(14, Content.Load<SpriteFont>("Fonts/Trebuchet_14px"));

                GameFacade.VectorFont = new FSO.UI.Framework.MSDFFont(Content.Load<FieldFont>("../Fonts/mobile"));
                GameFacade.EdithVectorFont = new FSO.UI.Framework.MSDFFont(Content.Load<FieldFont>("../Fonts/trebuchet"));
                GameFacade.EdithVectorFont.VectorScale = 0.366f;
                GameFacade.EdithVectorFont.Height = 15;
                GameFacade.EdithVectorFont.YOff = 11;

                FSO.UI.Framework.MSDFFont.MSDFEffect = Content.Load<Effect>("Effects/MSDFFont");

                vitaboyEffect = Content.Load<Effect>("Effects/Vitaboy"+((FSOEnvironment.SoftwareDepth)?"iOS":""));
                uiLayer = new UILayer(this);
            }
            catch (Exception e)
            {
                //MessageBox.Windows.Forms.MessageBox.Show("Content could not be loaded. Make sure that the FreeSO content has been compiled! (ContentSrc/TSOClientContent.mgcb)");
                Console.WriteLine(e.ToString());
                Exit();
            }

            FSO.Vitaboy.Avatar.setVitaboyEffect(vitaboyEffect);

            WeatherSounds.Load("Content");
        }

        /// <summary>
        /// UnloadContent will be called once per game and is the place to unload
        /// all content.
        /// </summary>
        /// <summary>
        /// Pushes the chosen AA level into worlds that already exist. Worlds created later pick it up in
        /// TS1GameScreen.InitializeLot, because the menu is normally used while no world exists.
        /// </summary>
        private void ApplyUpscale(int aa)
        {
            FSO.LotView.WorldConfig.Current.AA = aa;
            if (SceneMgr == null) return;
            foreach (var scene in SceneMgr.Scenes)
            {
                var world = scene as FSO.LotView.World;
                world?.ChangedWorldConfig(GraphicsDevice);
                world?.ChangeAAMode(GraphicsDevice);
            }
        }

        protected override void Draw(GameTime gameTime)
        {
            MouseInputPump.Poll();

            base.Draw(gameTime);

            TestMode.AfterDraw(GraphicsDevice);
        }

        protected override void UnloadContent()
        {
            // TODO: Unload any non ContentManager content here
            WeatherSounds.Unload();
        }


        protected override void OnExiting(object sender, ExitingEventArgs args)
        {
            base.OnExiting(sender, args);
            GameThread.SetKilled();
            args.Cancel = !TestMode.Quitting && !(GameFacade.Screens.CurrentUIScreen?.CloseAttempt() ?? true);
        }

        /// <summary>
        /// Allows the game to run logic such as updating the world,
        /// checking for collisions, gathering input, and playing audio.
        /// </summary>
        /// <param name="gameTime">Provides a snapshot of timing values.</param>
        protected override void Update(GameTime gameTime)
        {
            if (!HasUpdated)
            {
                this.IsMouseVisible = true;
                if (!FSOEnvironment.SoftwareKeyboard) AddTextInput();
                this.Window.Title = "Simitone";
                HasUpdated = true;
                GameFacade.Screens = uiLayer;
                GameController.EnterLoading();
            }
            GameThread.UpdateExecuting = true;

            if (HITVM.Get() != null) HITVM.Get().Tick();

            base.Update(gameTime);
            TestMode.Pump();
            GameThread.UpdateExecuting = false;
        }
    }
}
