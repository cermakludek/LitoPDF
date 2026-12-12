namespace LitoPDF.Drawing.Vector
{
    /// <summary>
    /// Shared constants of <see cref="Infrastructure.ICanvas.FillBlurredPath"/> (docs/adr/0006-box-appearance.md), so every
    /// canvas decides alike when a blur is drawn at all and how far it reaches.
    /// </summary>
    internal static class BlurredFill
    {
        /// <summary>A standard deviation up to this (in points of the current space) is drawn as a plain, sharp fill.</summary>
        public const float MinimumSigma = 0.05f;

        /// <summary>How far the blur reaches beyond the path, in standard deviations (the Gaussian is below 0.15 % there).</summary>
        public const float Extent = 3;
    }
}
