using _3D_Engine.Classes.Ragdoll;
using Jitter2.LinearMath;
using MathNet.Numerics.Statistics;

namespace _3D_Engine.Classes.NeuralNet
{

    public class FitnessObjective
    {
        public float weight;
        public Func<RagdollBody, float> fitnessFunction;

        public FitnessObjective(float weight, Func<RagdollBody, float> fitnessFunction)
        {
            this.weight = weight;
            this.fitnessFunction = fitnessFunction;
        }
    }

    public static class Objectives
    {
        public static float EvalProgressToTarget(JVector initialPosition, JVector finalPosition, JVector targetPosition)
        {
            float startDx = targetPosition.X - initialPosition.X;
            float startDz = targetPosition.Z - initialPosition.Z;
            float startDistance = MathF.Sqrt(startDx * startDx + startDz * startDz);

            float finalDx = targetPosition.X - finalPosition.X;
            float finalDz = targetPosition.Z - finalPosition.Z;
            float finalDistance = MathF.Sqrt(finalDx * finalDx + finalDz * finalDz);

            if (startDistance < 0.001f)
                return 0f;

            float progress = (startDistance - finalDistance) / startDistance;

            const float arrivalRadius = 10f;

            float arrivalBonus = finalDistance <= arrivalRadius ? 0.6f : 0f;

            return progress + arrivalBonus;
        }

        public static float EvalMultiPhaseTargetFollowing(RagdollBody ragdoll)
        {
            float total = 0f;
            int count = Math.Min(ragdoll.PhaseProgressMeters.Count, ragdoll.PhaseStartDistances.Count);
            for (int i = 0; i < count; i++)
            {
                float reference = MathF.Max(ragdoll.PhaseStartDistances[i], 1f);
                float finalProgress = Math.Clamp(ragdoll.PhaseProgressMeters[i] / reference, -1f, 1f);
                float meanProgress = i < ragdoll.PhaseMeanProgress.Count ? ragdoll.PhaseMeanProgress[i] : 0f;
                total += 0.5f * finalProgress + 0.5f * meanProgress;
                if (i < ragdoll.PhaseArrivals.Count && ragdoll.PhaseArrivals[i]) total += 2f;
            }
            return total;
        }

        public static float EvalEnergyUsed(float EnergyUsed, int stepsTaken)
        {
            if (stepsTaken <= 0)
                return 0;

            // EnergyUsed is a sum over every control step, so it has to be normalised by
            // the number of steps or the score is identically ~0 for any real creature.
            float meanEffort = EnergyUsed / stepsTaken;
            return 1f / (1f + meanEffort);
        }

        public static float EvalTimeTaken(float TimeTaken, bool reached)
        {
            if (TimeTaken <= 0 || !reached)
                return 0;

            // ~1.0 for an instant arrival, ~0.25 for one that takes the whole phase.
            return 1f / (1f + TimeTaken);
        }

    }

    public static class FitnessEval
    {
        public static float EvaluateFitness(RagdollBody ragdoll)
        {
            float totalFitness = 0f;

            foreach (FitnessObjective objective in ragdoll.fitnessObjectives)
            {
                totalFitness += objective.weight * objective.fitnessFunction(ragdoll);
            }
            return totalFitness;
        }
    }
}
