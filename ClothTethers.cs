using System;
using System.Collections.Generic;
using System.Numerics;

namespace Cloth;

internal static partial class Program
{
    static int[] TetherPin;
    static float[] TetherLength;
    static int TetherTopology;

    // A unilateral long-range constraint helps a small iteration budget carry
    // the weight of a dense sheet. It only limits extension: folds remain free.
    // Rebuild on scene/pin edits, never across a tear. Rubber gets more slack.
    static void BuildTethers()
    {
        TetherPin = new int[Pos.Length]; TetherLength = new float[Pos.Length];
        TetherTopology = Cons.Count;

        foreach (bool edge in _hAlive)
        {
            if (!edge)
            {
                TetherTopology = -1;
            }
        }

        foreach (bool edge in _vAlive)
        {
            if (!edge)
            {
                TetherTopology = -1;
            }
        }

        List<int> pins = [];

        for (int i = 0; i < Pinned.Length; i++)
        {
            if (Pinned[i])
            {
                pins.Add(i);
            }
        }

        for (int i = 0; i < Pos.Length; i++)
        {
            int nearest = -1; 
            float distance = float.MaxValue;

            foreach (int pin in pins)
            {
                float d = Vector3.DistanceSquared(Pos[i], Pos[pin]);

                if (d < distance)
                {
                    distance = d; 
                    nearest = pin;
                }
            }

            TetherPin[i] = nearest; 
            TetherLength[i] = MathF.Sqrt(distance) * 1.025f;
        }
    }

    static void SolveTethers()
    {
        if (TetherPin is null || Cons.Count != TetherTopology)
        {
            return;
        }

        for (int i = 0; i < Pos.Length; i++)
        {
            int pin = TetherPin[i];

            if (Pinned[i] || pin < 0 || !Pinned[pin])
            {
                continue;
            }

            Vector3 d = Pos[i] - Pos[pin];
            float len = d.Length();
            float limit = TetherLength[i] * (Mat.Struct > 0 ? 1.25f / 1.025f : 1f);

            if (len > limit)
            {
                Pos[i] = Pos[pin] + d * (limit / len);
            }
        }
    }
}
