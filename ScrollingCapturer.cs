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
    private const int MaxFrames = 24;
    private const int MaxTotalHeight = 16000;

    [DllImport("user32.dll")]
    private static extern void mouse_event(uint dwFlags, uint dx, uint dy, uint dwData, UIntPtr dwExtraInfo);

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    public static Task<ScrollCaptureResult> CaptureActiveTabAsync(
        SnapTarget browserTarget,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        return CaptureRegionAsync(browserTarget.ScreenContentBounds, browserTarget.WindowHandle, progress, ct);
    }

    public static async Task<ScrollCaptureResult> CaptureRegionAsync(
        Rectangle region,
        IntPtr focusWindowHandle,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        if (region.Width < 80 || region.Height < 100)
        {
            return new ScrollCaptureResult
            {
                IsSuccess = false,
                ErrorMessage = "Selected capture area is too small for scrolling capture."
            };
        }

        var frames = new List<Bitmap>();
        var sliceRects = new List<Rectangle>();
        Point originalCursor = Cursor.Position;

        try
        {
            if (focusWindowHandle != IntPtr.Zero)
            {
                progress?.Report("Focusing target window...");
                NativeUiHelper.ForceActivateWindow(focusWindowHandle);
                await Task.Delay(220, ct).ConfigureAwait(false);
            }
            else
            {
                await Task.Delay(160, ct).ConfigureAwait(false);
            }

            // Place cursor inside the scrollable region (slightly right of center to avoid fixed left sidebars)
            int scrollX = region.Left + (int)(region.Width * 0.65);
            int scrollY = region.Top + (int)(region.Height * 0.50);
            SetCursorPos(scrollX, scrollY);
            await Task.Delay(110, ct).ConfigureAwait(false);

            Bitmap firstFrame = CaptureRegion(region);
            frames.Add(firstFrame);
            sliceRects.Add(new Rectangle(0, 0, firstFrame.Width, firstFrame.Height));
            int totalHeight = firstFrame.Height;

            // Dynamic scroll zone & sticky header/footer bounds detected between Frame 1 and Frame 2
            bool dynamicZoneDetected = false;
            int dynLeft = Math.Min(24, region.Width / 12);
            int dynRight = region.Width - Math.Min(36, region.Width / 10);
            int staticTop = 0;
            int staticBottom = 0;

            progress?.Report("Capturing frame 1... Press Esc to stop");

            for (int step = 2; step <= MaxFrames && !ct.IsCancellationRequested; step++)
            {
                // Smaller scroll increments (3 wheel clicks) ensure generous 40-60% overlap for reliable stitching
                for (int w = 0; w < 3; w++)
                {
                    mouse_event(MouseEventfWheel, 0, 0, unchecked((uint)(-120)), UIntPtr.Zero);
                    await Task.Delay(26, ct).ConfigureAwait(false);
                }

                await Task.Delay(340, ct).ConfigureAwait(false);

                Bitmap nextFrame = CaptureRegion(region);
                Bitmap prevFrame = frames[frames.Count - 1];

                if (!dynamicZoneDetected)
                {
                    DetectDynamicZone(prevFrame, nextFrame, out dynLeft, out dynRight, out staticTop, out staticBottom);
                    dynamicZoneDetected = true;
                }

                if (AreFramesNearlyIdentical(prevFrame, nextFrame, dynLeft, dynRight, staticTop, staticBottom))
                {
                    nextFrame.Dispose();
                    break;
                }

                int overlapCutY = FindBestStitchCutY(
                    prevFrame,
                    nextFrame,
                    dynLeft,
                    dynRight,
                    staticTop,
                    staticBottom,
                    out int prevTrimBottom);

                if (overlapCutY < 0)
                {
                    // Fallback: skip detected sticky header if no strong overlap match was found
                    overlapCutY = Math.Max(staticTop, Math.Min(72, nextFrame.Height / 8));
                    prevTrimBottom = staticBottom;
                }

                // Trim sticky footer from previous slice so it is not duplicated in the middle
                if (prevTrimBottom > 0)
                {
                    var prevSlice = sliceRects[sliceRects.Count - 1];
                    int trimmedH = Math.Max(16, prevSlice.Height - prevTrimBottom);
                    totalHeight -= (prevSlice.Height - trimmedH);
                    sliceRects[sliceRects.Count - 1] = new Rectangle(prevSlice.X, prevSlice.Y, prevSlice.Width, trimmedH);
                }

                int newSliceH = nextFrame.Height - overlapCutY;
                if (newSliceH < 12)
                {
                    nextFrame.Dispose();
                    break;
                }

                if (totalHeight + newSliceH > MaxTotalHeight)
                {
                    newSliceH = Math.Max(0, MaxTotalHeight - totalHeight);
                }

                if (newSliceH < 12)
                {
                    nextFrame.Dispose();
                    break;
                }

                frames.Add(nextFrame);
                sliceRects.Add(new Rectangle(0, overlapCutY, nextFrame.Width, newSliceH));
                totalHeight += newSliceH;

                progress?.Report($"Capturing frame {step} ({totalHeight} px)... Press Esc to stop");

                if (totalHeight >= MaxTotalHeight)
                {
                    break;
                }
            }

            progress?.Report($"Stitching {frames.Count} frame(s)...");
            Bitmap stitched = StitchFrames(frames, sliceRects, region.Width, totalHeight, dynLeft, dynRight);

            return new ScrollCaptureResult
            {
                IsSuccess = true,
                Image = stitched,
                FramesCaptured = frames.Count
            };
        }
        catch (OperationCanceledException)
        {
            if (frames.Count > 0)
            {
                int totalH = sliceRects.Sum(r => r.Height);
                Bitmap partial = StitchFrames(frames, sliceRects, region.Width, Math.Max(1, totalH), 0, region.Width);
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

    private static Bitmap StitchFrames(
        List<Bitmap> frames,
        List<Rectangle> sliceRects,
        int width,
        int totalHeight,
        int dynLeft,
        int dynRight)
    {
        var stitched = new Bitmap(width, totalHeight, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(stitched);

        // If a fixed left sidebar was detected, fill the extended sidebar area with its base background color
        // instead of duplicating fixed sidebar items (like "Management" on GitHub)
        bool maskLeftSidebar = frames.Count > 1 && dynLeft > 60 && dynLeft < width / 2;
        Color leftBgColor = maskLeftSidebar
            ? frames[0].GetPixel(Math.Max(4, dynLeft / 2), Math.Max(4, frames[0].Height / 2))
            : Color.Transparent;

        int destY = 0;
        for (int i = 0; i < frames.Count; i++)
        {
            Rectangle src = sliceRects[i];
            if (i > 0 && maskLeftSidebar)
            {
                using var bgBrush = new SolidBrush(leftBgColor);
                g.FillRectangle(bgBrush, 0, destY, dynLeft, src.Height);

                var dynSrc = new Rectangle(dynLeft, src.Y, width - dynLeft, src.Height);
                var dynDst = new Rectangle(dynLeft, destY, width - dynLeft, src.Height);
                g.DrawImage(frames[i], dynDst, dynSrc, GraphicsUnit.Pixel);
            }
            else
            {
                var dst = new Rectangle(0, destY, src.Width, src.Height);
                g.DrawImage(frames[i], dst, src, GraphicsUnit.Pixel);
            }

            destY += src.Height;
        }

        return stitched;
    }

    private static Bitmap CaptureRegion(Rectangle screenRegion)
    {
        var bmp = new Bitmap(screenRegion.Width, screenRegion.Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.CopyFromScreen(screenRegion.Location, Point.Empty, screenRegion.Size);
        return bmp;
    }

    private static void DetectDynamicZone(
        Bitmap frame1,
        Bitmap frame2,
        out int dynLeft,
        out int dynRight,
        out int staticTop,
        out int staticBottom)
    {
        int w = frame1.Width;
        int h = frame1.Height;
        var rect = new Rectangle(0, 0, w, h);

        var data1 = frame1.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var data2 = frame2.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);

        try
        {
            int stride = Math.Abs(data1.Stride);
            byte[] buf1 = new byte[stride * h];
            byte[] buf2 = new byte[stride * h];
            Marshal.Copy(data1.Scan0, buf1, 0, buf1.Length);
            Marshal.Copy(data2.Scan0, buf2, 0, buf2.Length);

            // 1. Find horizontal columns where pixels actually changed (excludes fixed sidebars)
            int colStep = 8;
            int colCount = w / colStep;
            int[] colChanges = new int[colCount];

            for (int c = 0; c < colCount; c++)
            {
                int x = c * colStep;
                int changed = 0;
                for (int y = 20; y < h - 20; y += 6)
                {
                    int idx = y * stride + x * 4;
                    int diff = Math.Abs(buf1[idx] - buf2[idx])
                             + Math.Abs(buf1[idx + 1] - buf2[idx + 1])
                             + Math.Abs(buf1[idx + 2] - buf2[idx + 2]);
                    if (diff > 20) changed++;
                }
                colChanges[c] = changed;
            }

            int firstDynCol = 0;
            while (firstDynCol < colCount - 1 && colChanges[firstDynCol] < 3) firstDynCol++;

            int lastDynCol = colCount - 1;
            int rightMarginCols = Math.Max(2, 24 / colStep); // ignore scrollbar on far right
            if (lastDynCol > rightMarginCols) lastDynCol -= rightMarginCols;
            while (lastDynCol > firstDynCol && colChanges[lastDynCol] < 3) lastDynCol--;

            dynLeft = firstDynCol * colStep;
            dynRight = Math.Min(w - 20, (lastDynCol + 1) * colStep);

            if (dynRight - dynLeft < w / 4)
            {
                dynLeft = Math.Min(20, w / 12);
                dynRight = w - Math.Min(32, w / 10);
            }

            // 2. Detect sticky header height (unchanged top rows inside dynamic horizontal band)
            staticTop = 0;
            int maxStickyTop = Math.Min(220, h / 3);
            for (int y = 0; y < maxStickyTop; y += 2)
            {
                int rowChanged = 0;
                int rowOffset = y * stride;
                for (int x = dynLeft; x < dynRight; x += 8)
                {
                    int idx = rowOffset + x * 4;
                    int diff = Math.Abs(buf1[idx] - buf2[idx])
                             + Math.Abs(buf1[idx + 1] - buf2[idx + 1])
                             + Math.Abs(buf1[idx + 2] - buf2[idx + 2]);
                    if (diff > 18) rowChanged++;
                }

                if (rowChanged >= 3)
                {
                    staticTop = y;
                    break;
                }
            }

            // 3. Detect sticky footer height (unchanged bottom rows inside dynamic horizontal band)
            staticBottom = 0;
            int maxStickyBottom = Math.Min(140, h / 5);
            for (int offset = 0; offset < maxStickyBottom; offset += 2)
            {
                int y = h - 1 - offset;
                int rowChanged = 0;
                int rowOffset = y * stride;
                for (int x = dynLeft; x < dynRight; x += 8)
                {
                    int idx = rowOffset + x * 4;
                    int diff = Math.Abs(buf1[idx] - buf2[idx])
                             + Math.Abs(buf1[idx + 1] - buf2[idx + 1])
                             + Math.Abs(buf1[idx + 2] - buf2[idx + 2]);
                    if (diff > 18) rowChanged++;
                }

                if (rowChanged >= 3)
                {
                    staticBottom = offset;
                    break;
                }
            }
        }
        finally
        {
            frame1.UnlockBits(data1);
            frame2.UnlockBits(data2);
        }
    }

    private static bool AreFramesNearlyIdentical(Bitmap a, Bitmap b, int dynLeft, int dynRight, int staticTop, int staticBottom)
    {
        int w = a.Width;
        int h = a.Height;
        int topY = Math.Clamp(staticTop + 12, 8, h / 2);
        int botY = Math.Clamp(h - staticBottom - 12, topY + 10, h - 8);

        var rect = new Rectangle(0, 0, w, h);
        var dataA = a.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var dataB = b.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);

        try
        {
            int stride = Math.Abs(dataA.Stride);
            byte[] bufA = new byte[stride * h];
            byte[] bufB = new byte[stride * h];
            Marshal.Copy(dataA.Scan0, bufA, 0, bufA.Length);
            Marshal.Copy(dataB.Scan0, bufB, 0, bufB.Length);

            int totalSamples = 0;
            int diffSamples = 0;

            for (int y = topY; y < botY; y += 6)
            {
                int rowOffset = y * stride;
                for (int x = dynLeft; x < dynRight; x += 10)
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
            return ((double)diffSamples / totalSamples) < 0.006;
        }
        finally
        {
            a.UnlockBits(dataA);
            b.UnlockBits(dataB);
        }
    }

    private static int FindBestStitchCutY(
        Bitmap prev,
        Bitmap next,
        int dynLeft,
        int dynRight,
        int staticTop,
        int staticBottom,
        out int prevTrimBottom)
    {
        prevTrimBottom = staticBottom;
        int w = prev.Width;
        int h = prev.Height;
        int usableH = h - staticTop - staticBottom;
        if (usableH < 140 || dynRight - dynLeft < 60) return -1;

        int stripHeight = Math.Min(76, usableH / 3);
        int bottomMargin = Math.Max(staticBottom + 10, Math.Min(36, h / 16));
        int prevStripY = h - bottomMargin - stripHeight;
        if (prevStripY <= staticTop + 12) return -1;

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

            // Pre-identify high-contrast (text/edge) sample points in prevStrip so dark flat backgrounds do not cause false matches
            var sampleOffsets = new List<(int Sy, int X, int Weight)>();
            for (int sy = 0; sy < stripHeight; sy += 3)
            {
                int rowPrev = (prevStripY + sy) * stride;
                for (int x = dynLeft + 4; x < dynRight - 4; x += 6)
                {
                    int idx = rowPrev + x * 4;
                    int idxRight = rowPrev + (x + 3) * 4;
                    int localGrad = Math.Abs(bufPrev[idx] - bufPrev[idxRight])
                                  + Math.Abs(bufPrev[idx + 1] - bufPrev[idxRight + 1])
                                  + Math.Abs(bufPrev[idx + 2] - bufPrev[idxRight + 2]);

                    // Weight edge/text pixels 5x higher than flat background pixels
                    int weight = localGrad > 24 ? 5 : 1;
                    sampleOffsets.Add((sy, x, weight));
                }
            }

            if (sampleOffsets.Count == 0) return -1;

            int bestY = -1;
            double bestScore = double.MaxValue;

            int minSearchY = staticTop;
            int maxSearchY = prevStripY - 10;

            for (int candY = maxSearchY; candY >= minSearchY; candY -= 2)
            {
                long weightedDiff = 0;
                long totalWeight = 0;

                for (int i = 0; i < sampleOffsets.Count; i++)
                {
                    var (sy, x, weight) = sampleOffsets[i];
                    int offPrev = (prevStripY + sy) * stride + x * 4;
                    int offNext = (candY + sy) * stride + x * 4;

                    int diff = Math.Abs(bufPrev[offPrev] - bufNext[offNext])
                             + Math.Abs(bufPrev[offPrev + 1] - bufNext[offNext + 1])
                             + Math.Abs(bufPrev[offPrev + 2] - bufNext[offNext + 2]);

                    weightedDiff += (long)diff * weight;
                    totalWeight += weight;
                }

                double score = (double)weightedDiff / (totalWeight * 3.0);
                if (score < bestScore)
                {
                    bestScore = score;
                    bestY = candY;
                    if (score < 0.8) break;
                }
            }

            // Refine +/- 1px around bestY for pixel-exact seam
            if (bestY >= minSearchY)
            {
                int refinedY = bestY;
                double refinedScore = bestScore;
                for (int candY = Math.Max(minSearchY, bestY - 1); candY <= Math.Min(maxSearchY, bestY + 1); candY++)
                {
                    long weightedDiff = 0;
                    long totalWeight = 0;
                    for (int i = 0; i < sampleOffsets.Count; i++)
                    {
                        var (sy, x, weight) = sampleOffsets[i];
                        int offPrev = (prevStripY + sy) * stride + x * 4;
                        int offNext = (candY + sy) * stride + x * 4;
                        int diff = Math.Abs(bufPrev[offPrev] - bufNext[offNext])
                                 + Math.Abs(bufPrev[offPrev + 1] - bufNext[offNext + 1])
                                 + Math.Abs(bufPrev[offPrev + 2] - bufNext[offNext + 2]);
                        weightedDiff += (long)diff * weight;
                        totalWeight += weight;
                    }
                    double score = (double)weightedDiff / (totalWeight * 3.0);
                    if (score < refinedScore)
                    {
                        refinedScore = score;
                        refinedY = candY;
                    }
                }
                bestY = refinedY;
                bestScore = refinedScore;
            }

            if (bestY >= minSearchY && bestScore < 9.5)
            {
                prevTrimBottom = bottomMargin;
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
