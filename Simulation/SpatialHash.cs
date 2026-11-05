using System.Numerics;

namespace Cloth.Simulation;

/// <summary>
/// Uniform grid for particle self-contact, stored as bucket chains over fixed arrays so a rebuild
/// every substep allocates nothing. Particles closer than the cell size are always in the same or
/// an adjacent cell.
/// </summary>
internal sealed class SpatialHash(int capacity)
{
    const int TableSize = 8192; // power of two, comfortably above the particle count
    readonly int[] heads = new int[TableSize];
    readonly int[] next = new int[capacity];
    readonly long[] keys = new long[capacity];
    float cellSize = 1f;

    public void Build(ReadOnlySpan<Vector3> positions, float cell)
    {
        cellSize = cell;
        Array.Fill(heads, -1);
        for (int k = 0; k < positions.Length; k++)
        {
            long key = Pack(Cell(positions[k]));
            keys[k] = key;
            int bucket = Bucket(key);
            next[k] = heads[bucket];
            heads[bucket] = k;
        }
    }

    /// <summary>
    /// Every particle in the position's own cell and the 13 cells after it in scan order. Visiting
    /// each unordered pair of cells once, plus the own cell with an index test, covers every pair.
    /// </summary>
    public NeighbourEnumerator Neighbours(Vector3 position) => new(this, Cell(position));

    public struct NeighbourEnumerator(SpatialHash hash, (int X, int Y, int Z) centre)
    {
        const int CentreCell = 13, FirstCell = CentreCell;
        int cell = FirstCell - 1, current = -1;
        long key;

        public readonly int Current => current;
        /// <summary>True while the current particle shares the cell of the query position.</summary>
        public readonly bool SameCell => cell == CentreCell;

        public bool MoveNext()
        {
            while (true)
            {
                if (current >= 0)
                    current = hash.next[current];
                while (current < 0)
                {
                    if (++cell >= 27)
                        return false;
                    key = Pack((centre.X + cell % 3 - 1, centre.Y + cell / 3 % 3 - 1, centre.Z + cell / 9 - 1));
                    current = hash.heads[Bucket(key)];
                }
                if (hash.keys[current] == key) // the bucket may be shared by unrelated cells
                    return true;
            }
        }
    }

    (int X, int Y, int Z) Cell(Vector3 p) =>
        ((int)MathF.Floor(p.X / cellSize), (int)MathF.Floor(p.Y / cellSize), (int)MathF.Floor(p.Z / cellSize));

    static long Pack((int X, int Y, int Z) cell) =>
        (Wrap(cell.X)) | (Wrap(cell.Y) << 21) | (Wrap(cell.Z) << 42);

    static long Wrap(int coordinate) => (long)(uint)(coordinate + (1 << 20)) & 0x1FFFFF;

    static int Bucket(long key)
    {
        ulong h = (ulong)key * 0x9E3779B97F4A7C15ul;
        return (int)(h >> 51) & (TableSize - 1);
    }
}
