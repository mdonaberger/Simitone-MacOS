using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Simitone.Client
{
    /// <summary>
    /// How the game's frame is scaled onto the window.
    /// </summary>
    public enum UpscaleMode
    {
        /// <summary>Point sampling: hard pixel edges, no blending. Closest to the original 2D art.</summary>
        Nearest = 0,
        /// <summary>Linear sampling: smooth, slightly soft.</summary>
        Bilinear = 1
    }

    /// <summary>
    /// Presents the game's frame at window size with a chosen filter.
    ///
    /// The game draws into a canvas larger than the window on high-density displays (the UI is laid
    /// out at a smaller scale so elements keep their physical size), so the final image must be
    /// resampled. Doing it here keeps that under our control; leaving it to the window server gives a
    /// soft image with sampling seams along UI edges.
    ///
    /// Both modes are pure sampler-state choices, so no effect content is needed. Anything stronger
    /// (unsharp masking, xBR, FSR) needs a pixel shader built by the MonoGame content pipeline, which
    /// currently requires wine on macOS; that is why only these two are offered.
    /// </summary>
    public class FramePresenter : IDisposable
    {
        private readonly GraphicsDevice Device;
        private readonly SpriteBatch Batch;

        private RenderTarget2D Scene;
        private int Width, Height;

        public UpscaleMode Mode = UpscaleMode.Nearest;

        public FramePresenter(GraphicsDevice device, int width, int height)
        {
            Device = device;
            Batch = new SpriteBatch(device);
            Resize(width, height);
        }

        public void Resize(int width, int height)
        {
            width = Math.Max(1, width);
            height = Math.Max(1, height);
            if (width == Width && height == Height && Scene != null) return;

            Scene?.Dispose();
            Width = width;
            Height = height;
            Scene = new RenderTarget2D(Device, width, height, false, SurfaceFormat.Color, DepthFormat.None);
        }

        /// <summary>Render target the game should draw this frame into.</summary>
        public RenderTarget2D SceneTarget => Scene;

        public void Present(RenderTarget2D scene, int windowWidth, int windowHeight)
        {
            Device.SetRenderTarget(null);
            var sampler = Mode == UpscaleMode.Nearest ? SamplerState.PointClamp : SamplerState.LinearClamp;
            Batch.Begin(blendState: BlendState.Opaque, samplerState: sampler);
            Batch.Draw(scene, new Rectangle(0, 0, windowWidth, windowHeight), Color.White);
            Batch.End();
        }

        public void Dispose()
        {
            Scene?.Dispose();
            Batch?.Dispose();
            Scene = null;
        }
    }
}
