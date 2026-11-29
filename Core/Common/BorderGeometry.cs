#nullable disable
using System;
using System.Collections.Generic;

namespace Retrotrauma.Common
{
    /// <summary>
    /// Works out where the screen cut-out sits inside a console shell image.
    ///
    /// Kept free of any game reference so the headless harness can test it: the
    /// caller flattens the image to a transparency mask and this decides the geometry.
    /// </summary>
    public static class BorderGeometry
    {
        /// <summary>
        /// Finds the interior transparent rectangle of a shell image.
        ///
        /// Transparency that touches the outside edge is the shell's own silhouette --
        /// rounded corners and the like -- so it is flooded away from the borders first.
        /// Whatever transparency survives is the screen hole.
        /// </summary>
        /// <param name="transparent">
        /// Row-major transparency mask, <paramref name="width"/> * <paramref name="height"/>
        /// entries, first row at the TOP of the image.
        /// </param>
        /// <returns>False when the image has no enclosed transparent region.</returns>
        public static bool TryFindScreenHole(
            bool[] transparent, int width, int height,
            out int holeX, out int holeY, out int holeWidth, out int holeHeight)
        {
            holeX = holeY = holeWidth = holeHeight = 0;

            if (transparent == null || width <= 0 || height <= 0) return false;
            if (transparent.Length < width * height) return false;

            var outside = new bool[width * height];
            var queue = new Queue<int>();

            void Seed(int x, int y)
            {
                int index = y * width + x;
                if (outside[index] || !transparent[index]) return;
                outside[index] = true;
                queue.Enqueue(index);
            }

            for (int x = 0; x < width; x++)
            {
                Seed(x, 0);
                Seed(x, height - 1);
            }

            for (int y = 0; y < height; y++)
            {
                Seed(0, y);
                Seed(width - 1, y);
            }

            while (queue.Count > 0)
            {
                int index = queue.Dequeue();
                int x = index % width;
                int y = index / width;

                if (x > 0) Seed(x - 1, y);
                if (x < width - 1) Seed(x + 1, y);
                if (y > 0) Seed(x, y - 1);
                if (y < height - 1) Seed(x, y + 1);
            }

            int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;

            for (int y = 0; y < height; y++)
            {
                int row = y * width;
                for (int x = 0; x < width; x++)
                {
                    int index = row + x;
                    if (outside[index] || !transparent[index]) continue;

                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }

            if (maxX < 0) return false;

            holeX = minX;
            holeY = minY;
            holeWidth = maxX - minX + 1;
            holeHeight = maxY - minY + 1;
            return true;
        }
    }
}
