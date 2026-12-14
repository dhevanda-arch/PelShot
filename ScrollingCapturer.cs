using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace PelShot;

public sealed class ScrollCaptureResult : IDisposable
{
    public bool IsSuccess { get; init; }
    public Bitmap? Image { get; init; }
    public int FramesCaptured { get; init; }
    public string? ErrorMessage { get; init; }

    public void Dispose()
    {
        Image?.Dispose();
    }
}

public static class ScrollingCapturer
{
    private const uint MouseEventfWheel = 0x0800;
    private const int MaxFrames = 18;
    private const int MaxTotalHeight = 15000;

    [DllImport("user32.dll")]
    private static extern void mouse_event(uint dwFlags, uint dx, uint dy, uint dwData, UIntPtr dwExtraInfo);

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    public static async Task<ScrollCaptureResult> CaptureActiveTabAsync(
        SnapTarget browserTarget,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        Rectangle region = browserTarget.ScreenContentBounds;
        if (region.Width < 100 || region.Height < 120)
        {
            return new ScrollCaptureResult
            {
                IsSuccess = false,
                ErrorMessage = "Browser content area is too small to capture."
            };
        }

        var frames = new List<Bitmap>();
        var sliceRects = new List<Rectangle>();
        Point originalCursor = Cursor.Position;

        try
        {
            progress?.Report("Focusing browser tab...");
            NativeUiHelper.ForceActivateWindow(browserTarget.WindowHandle);
            await Task.Delay(240, ct).ConfigureAwait(false);

            // Position cursor inside content area (near right-center to avoid hovering links/popups)
            int scrollX = region.Left + (int)(region.Width * 0.85);
            int scrollY = region.Top + (int)(region.Height * 0.50);
            SetCursorPos(scrollX, scrollY);
            await Task.Delay(120, ct).ConfigureAwait(false);

            // Capture first viewport
            Bitmap firstFrame = CaptureRegion(region);
            frames.Add(firstFrame);
            sliceRects.Add(new Rectangle(0, 0, firstFrame.Width, firstFrame.Height));
            int totalHeight = firstFrame.Height;

            progress?.Report($"Capturing page (frame 1)... Press Esc to stop");

            for (int step = 2; step <= MaxFrames && !ct.IsCancellationRequested; step++)
            {
                // Scroll down ~5 wheel clicks
                for (int w = 0; w < 5; w++)
                {
                    mouse_event(MouseEventfWheel, 0, 0, unchecked((uint)(-120)), UIntPtr.Zero);
                    await Task.Delay(22, ct).ConfigureAwait(false);
                }

                // Wait for smooth scroll animation and lazy-loaded images
                await Task.Delay(340, ct).ConfigureAwait(false);

                Bitmap nextFrame = CaptureRegion(region);
                Bitmap prevFrame = frames[frames.Count - 1];

                // Stop if we reached the bottom (identical frames)
                if (AreFramesNearlyIdentical(prevFrame, nextFrame))
                {
                    nextFrame.Dispose();
                    break;
                }

                int overlapSliceStart = FindStitchCutY(prevFrame, nextFrame, out int prevTrimBottom);
                if (overlapSliceStart < 0)
                {
                    // Fallback if page jumped without clear overlap (skip potential sticky header)
                    int stickySkip = Math.Min(96, nextFrame.Height / 6);
                    overlapSliceStart = stickySkip;
                    prevTrimBottom = 0;
                }

                // Trim sticky footer from previous slice if matched above bottom
                if (prevTrimBottom > 0)
                {
                    var prevSlice = sliceRects[sliceRects.Count - 1];
                    int trimmedH = Math.Max(10, prevSlice.Height - prevTrimBottom);
                    totalHeight -= (prevSlice.Height - trimmedH);
                    sliceRects[sliceRects.Count - 1] = new Rectangle(prevSlice.X, prevSlice.Y, prevSlice.Width, trimmedH);
                }

                int newSliceH = nextFrame.Height - overlapSliceStart;
                if (newSliceH < 16)
                {
                    nextFrame.Dispose();
                    break;
                }

                if (totalHeight + newSliceH > MaxTotalHeight)
                {
                    newSliceH = Math.Max(0, MaxTotalHeight - totalHeight);
                }

                if (newSliceH < 16)
                {
                    nextFrame.Dispose();
                    break;
                }

                frames.Add(nextFrame);
                sliceRects.Add(new Rectangle(0, overlapSliceStart, nextFrame.Width, newSliceH));
                totalHeight += newSliceH;

                progress?.Report($"Capturing page (frame {step}, {totalHeight} px)... Press Esc to stop");

                if (totalHeight >= MaxTotalHeight)
                {
                    break;
                }
            }

            progress?.Report($"Stitching {frames.Count} frame(s)...");
            Bitmap stitched = new Bitmap(region.Width, totalHeight, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(stitched))
            {
                int destY = 0;
                for (int i = 0; i < frames.Count; i++)
                {
                    Rectangle src = sliceRects[i];
                    Rectangle dst = new Rectangle(0, destY, src.Width, src.Height);
                    g.DrawImage(frames[i], dst, src, GraphicsUnit.Pixel);
                    destY += src.Height;
                }
            }

            return new ScrollCaptureResult
            {
                IsSuccess = true,
                Image = stitched,
                FramesCaptured = frames.Count
            };
        }
        catch (OperationCanceledException)
        {
            // If user pressed Esc mid-scroll and we already have frames, stitch what we captured
            if (frames.Count > 0)
            {
                int totalH = sliceRects.Sum(r => r.Height);
                Bitmap partial = new Bitmap(region.Width, Math.Max(1, totalH), PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(partial))
                {
                    int destY = 0;
                    for (int i = 0; i < frames.Count; i++)
                    {
                        Rectangle src = sliceRects[i];
                        g.DrawImage(frames[i], new Rectangle(0, destY, src.Width, src.Height), src, GraphicsUnit.Pixel);
                        destY += src.Height;
                    }
                }

                return new ScrollCaptureResult
                {
                    IsSuccess = true,
                    Image = partial,
                    FramesCaptured = frames.Count
                };
            }

            return new ScrollCaptureResult
            {
                IsSuccess = false,
                ErrorMessage = "Scrolling capture cancelled."
            };
        }
        catch (Exception ex)
        {
            return new ScrollCaptureResult
            {
                IsSuccess = false,
                ErrorMessage = $"Scrolling capture failed: {ex.Message}"
            };
        }
        finally
        {
            SetCursorPos(originalCursor.X, originalCursor.Y);
            foreach (var bmp in frames)
            {
                bmp.Dispose();
            }
        }
    }

    private static Bitmap CaptureRegion(Rectangle screenRegion)
    {
        var bmp = new Bitmap(screenRegion.Width, screenRegion.Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.CopyFromScreen(screenRegion.Location, Point.Empty, screenRegion.Size);
        return bmp;
    }

    private static bool AreFramesNearlyIdentical(Bitmap a, Bitmap b)
    {
        int w = a.Width;
        int h = a.Height;
        int marginX = Math.Min(32, w / 10);
        int marginY = Math.Min(32, h / 10);

        var rect = new Rectangle(0, 0, w, h);
        var dataA = a.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var dataB = b.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);

        try
        {
            byte[] bufA = new byte[Math.Abs(dataA.Stride) * h];
            byte[] bufB = new byte[Math.Abs(dataB.Stride) * h];
            Marshal.Copy(dataA.Scan0, bufA, 0, bufA.Length);
            Marshal.Copy(dataB.Scan0, bufB, 0, bufB.Length);

            int stride = Math.Abs(dataA.Stride);
            int totalSamples = 0;
            int diffSamples = 0;

            for (int y = marginY; y < h - marginY; y += 8)
            {
                int rowOffset = y * stride;
                for (int x = marginX; x < w - marginX - 24; x += 12)
                {
                    int idx = rowOffset + x * 4;
                    int diff = Math.Abs(bufA[idx] - bufB[idx])
                             + Math.Abs(bufA[idx + 1] - bufB[idx + 1])
                             + Math.Abs(bufA[idx + 2] - bufB[idx + 2]);
                    totalSamples++;
                    if (diff > 18) diffSamples++;
                }
            }

            if (totalSamples == 0) return true;
            return ((double)diffSamples / totalSamples) < 0.008;
        }
        finally
        {
            a.UnlockBits(dataA);
            b.UnlockBits(dataB);
        }
    }

    private static int FindStitchCutY(Bitmap prev, Bitmap next, out int prevTrimBottom)
    {
        prevTrimBottom = 0;
        int w = prev.Width;
        int h = prev.Height;
        if (h < 180 || w < 100) return -1;

        int stripHeight = 40;
        int bottomSkip = Math.Min(48, h / 12);
        int prevStripY = h - bottomSkip - stripHeight;
        if (prevStripY < 40) return -1;

        int leftSkip = Math.Min(28, w / 12);
        int rightSkip = Math.Min(42, w / 8); // ignore right scrollbar

        var rect = new Rectangle(0, 0, w, h);
        var dataPrev = prev.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var dataNext = next.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);

        try
        {
            int stride = Math.Abs(dataPrev.Stride);
            byte[] bufPrev = new byte[stride * h];
            byte[] bufNext = new byte[stride * h];
            Marshal.Copy(dataPrev.Scan0, bufPrev, 0, bufPrev.Length);
            Marshal.Copy(dataNext.Scan0, bufNext, 0, bufNext.Length);

            int bestY = -1;
            double bestMad = double.MaxValue;

            // Search candidate positions in `next` above prevStripY
            int maxSearchY = prevStripY - 14;
            int minSearchY = 0;

            for (int candY = maxSearchY; candY >= minSearchY; candY -= 2)
            {
                long sumDiff = 0;
                int count = 0;

                for (int sy = 0; sy < stripHeight; sy += 4)
                {
                    int rowPrev = (prevStripY + sy) * stride;
                    int rowNext = (candY + sy) * stride;
                    for (int x = leftSkip; x < w - rightSkip; x += 10)
                    {
                        int off = x * 4;
                        sumDiff += Math.Abs(bufPrev[rowPrev + off] - bufNext[rowNext + off])
                                 + Math.Abs(bufPrev[rowPrev + off + 1] - bufNext[rowNext + off + 1])
                                 + Math.Abs(bufPrev[rowPrev + off + 2] - bufNext[rowNext + off + 2]);
                        count++;
                    }
                }

                if (count == 0) continue;
                double mad = (double)sumDiff / (count * 3.0);
                if (mad < bestMad)
                {
                    bestMad = mad;
                    bestY = candY;
                    if (mad < 1.2) break; // Near-exact pixel match found
                }
            }

            if (bestY >= 0 && bestMad < 12.5)
            {
                prevTrimBottom = bottomSkip;
                return bestY + stripHeight;
            }

            return -1;
        }
        finally
        {
            prev.UnlockBits(dataPrev);
            next.UnlockBits(dataNext);
        }
    }
}
