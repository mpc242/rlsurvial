using System;
using LastSpark.Foundation.Pooling;
using UnityEngine;

namespace LastSpark.Feature.WaveAi
{
    /// <summary>
    /// Flat-array zero-GC <c>2x2</c> spatial hash grid partitioning active enemies across
    /// the <c>48x32</c> arena (<c>Story 7-2</c>, <c>TR-wave-ai-002</c>, <c>ADR-0001</c>).
    /// Stores flat <c>int[] cellHeads</c> and <c>int[] nextIndex</c> buffers so neighbor
    /// separation queries evaluate at most <c>maxNeighbors</c> (<c>6</c>) nearby enemies with <c>0 B</c> GC.
    /// </summary>
    public sealed class SpatialHashGrid2D
    {
        /// <summary>Spatial hash cell edge length in world units (<c>2.0u</c>).</summary>
        public const float DefaultCellSize = 2.0f;

        /// <summary>Maximum grid columns covering <c>[-24, +24]</c> at <c>2.0u</c> resolution.</summary>
        public const int DefaultGridColumns = 24;

        /// <summary>Maximum grid rows covering <c>[-16, +16]</c> at <c>2.0u</c> resolution.</summary>
        public const int DefaultGridRows = 16;

        private readonly float cellSize;
        private readonly float invCellSize;
        private readonly float minX;
        private readonly float minY;
        private readonly int columns;
        private readonly int rows;
        private readonly int[] cellHeads;
        private readonly int[] nextIndex;

        /// <summary>Last count of neighbor candidates inspected during the most recent query (for deterministic diagnostics).</summary>
        public int LastQueriedNeighborCount { get; private set; }

        /// <summary>Constructs a pre-allocated <c>2x2</c> spatial hash grid (<c>384</c> cells, <c>120</c> slots).</summary>
        public SpatialHashGrid2D(
            int capacity = PoolConfigSO.DefaultMaxActiveEnemies,
            float cellEdgeSize = DefaultCellSize,
            int gridColumns = DefaultGridColumns,
            int gridRows = DefaultGridRows)
        {
            columns = Mathf.Max(1, gridColumns);
            rows = Mathf.Max(1, gridRows);
            cellSize = Mathf.Max(0.5f, cellEdgeSize);
            invCellSize = 1f / cellSize;
            minX = -0.5f * columns * cellSize;
            minY = -0.5f * rows * cellSize;
            cellHeads = new int[columns * rows];
            nextIndex = new int[Mathf.Max(1, capacity)];
            Clear();
        }

        /// <summary>Resets all bucket heads and linked indices in <c>O(Cells + Slots)</c> with <c>0 B</c> GC.</summary>
        public void Clear()
        {
            Array.Fill(cellHeads, -1);
            Array.Fill(nextIndex, -1);
            LastQueriedNeighborCount = 0;
        }

        /// <summary>Inserts active enemy slot <paramref name="slotIndex"/> at <paramref name="worldPosition"/>.</summary>
        public void Insert(int slotIndex, Vector2 worldPosition)
        {
            if (slotIndex < 0 || slotIndex >= nextIndex.Length)
            {
                return;
            }

            int cellIdx = ComputeCellIndex(worldPosition);
            nextIndex[slotIndex] = cellHeads[cellIdx];
            cellHeads[cellIdx] = slotIndex;
        }

        /// <summary>
        /// Evaluates soft separation force away from up to <paramref name="maxNeighbors"/> (<c>6</c>)
        /// surrounding enemies within <paramref name="separationRadius"/> with <c>0 B</c> heap allocation.
        /// </summary>
        public Vector2 ComputeSeparation(
            int selfSlotIndex,
            Vector2[] positions,
            float separationRadius = 0.9f,
            int maxNeighbors = 6)
        {
            if (positions == null || selfSlotIndex < 0 || selfSlotIndex >= nextIndex.Length || maxNeighbors <= 0)
            {
                LastQueriedNeighborCount = 0;
                return Vector2.zero;
            }

            Vector2 selfPos = positions[selfSlotIndex];
            GetCellCoords(selfPos, out int cx, out int cy);
            float radiusSqr = separationRadius * separationRadius;
            float invRadius = separationRadius > 0.001f ? (1f / separationRadius) : 1f;

            Vector2 pushSum = Vector2.zero;
            int checkedNeighbors = 0;

            for (int dy = -1; dy <= 1 && checkedNeighbors < maxNeighbors; dy++)
            {
                int ny = cy + dy;
                if (ny < 0 || ny >= rows)
                {
                    continue;
                }

                for (int dx = -1; dx <= 1 && checkedNeighbors < maxNeighbors; dx++)
                {
                    int nx = cx + dx;
                    if (nx < 0 || nx >= columns)
                    {
                        continue;
                    }

                    int cellIdx = (ny * columns) + nx;
                    int cursor = cellHeads[cellIdx];
                    while (cursor >= 0 && checkedNeighbors < maxNeighbors)
                    {
                        int nextCursor = nextIndex[cursor];
                        if (cursor != selfSlotIndex)
                        {
                            Vector2 delta = selfPos - positions[cursor];
                            float distSqr = delta.sqrMagnitude;
                            if (distSqr <= radiusSqr)
                            {
                                checkedNeighbors++;
                                if (distSqr > 1e-6f)
                                {
                                    float dist = Mathf.Sqrt(distSqr);
                                    float falloff = Mathf.Clamp01((separationRadius - dist) * invRadius);
                                    pushSum += (delta / dist) * falloff;
                                }
                                else
                                {
                                    // Deterministic tiny stagger when exact overlap occurs at spawn
                                    float angle = (selfSlotIndex % 8) * (Mathf.PI * 0.25f);
                                    pushSum += new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                                }
                            }
                        }

                        cursor = nextCursor;
                    }
                }
            }

            LastQueriedNeighborCount = checkedNeighbors;
            return pushSum;
        }

        private int ComputeCellIndex(Vector2 pos)
        {
            GetCellCoords(pos, out int col, out int row);
            return (row * columns) + col;
        }

        private void GetCellCoords(Vector2 pos, out int col, out int row)
        {
            int rawCol = Mathf.FloorToInt((pos.x - minX) * invCellSize);
            int rawRow = Mathf.FloorToInt((pos.y - minY) * invCellSize);
            col = Mathf.Clamp(rawCol, 0, columns - 1);
            row = Mathf.Clamp(rawRow, 0, rows - 1);
        }
    }
}
