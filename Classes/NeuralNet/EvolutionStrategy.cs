using MathNet.Numerics.LinearAlgebra;

namespace _3D_Engine.Classes.NeuralNet
{
    /// <summary>
    /// Experimental mirrored, rank-based evolution strategy. A generation consists of a
    /// centre, paired perturbations, and (when space permits) the preceding generation's
    /// best candidate. Candidates must be evaluated on the same complete set of schedules.
    /// </summary>
    public sealed class EvolutionStrategy
    {
        private const float NoiseScale = 0.10f;
        private const float LearningRate = 0.08f;
        private readonly Random random = new Random();
        private NeuralNetwork centre;
        private readonly List<NeuralNetwork> directions = new List<NeuralNetwork>();

        public EvolutionStrategy(NeuralNetwork initial)
        {
            centre = initial.Copy();
        }

        public Generation CreatePopulation(int count, NeuralNetwork? champion)
        {
            if (count < 3) throw new ArgumentException("ES needs at least three candidates.");
            directions.Clear();
            var population = new List<NeuralNetwork>(count) { centre.Copy() };
            int pairs = (count - 1) / 2;
            for (int i = 0; i < pairs; i++)
            {
                NeuralNetwork direction = centre.Copy();
                FillDirection(direction);
                directions.Add(direction);
                NeuralNetwork plus = centre.Copy();
                NeuralNetwork minus = centre.Copy();
                AddScaled(plus, direction, NoiseScale);
                AddScaled(minus, direction, -NoiseScale);
                population.Add(plus);
                population.Add(minus);
            }
            // For even populations, evaluate last generation's best on the current bank.
            if (population.Count < count) population.Add((champion ?? centre).Copy());
            return new Generation(population);
        }

        public Generation Evolve(List<NeuralNetwork> evaluated)
        {
            int pairs = directions.Count;
            if (evaluated.Count < 1 + 2 * pairs || pairs == 0)
                throw new InvalidOperationException("ES population does not match its perturbations.");

            // Only mirrored samples contribute to the update. Ties get the same rank;
            // otherwise a completely flat objective would cause an arbitrary drift.
            var order = Enumerable.Range(1, pairs * 2)
                .OrderBy(i => float.IsFinite(evaluated[i].FitnessScore) ? evaluated[i].FitnessScore : float.MinValue)
                .ToArray();
            float[] ranks = new float[evaluated.Count];
            int start = 0;
            while (start < order.Length)
            {
                int end = start + 1;
                float value = evaluated[order[start]].FitnessScore;
                while (end < order.Length && evaluated[order[end]].FitnessScore == value) end++;
                float rank = ((start + end - 1) * 0.5f / (order.Length - 1)) - 0.5f;
                for (int i = start; i < end; i++) ranks[order[i]] = rank;
                start = end;
            }

            for (int i = 0; i < pairs; i++)
            {
                float weight = LearningRate * (ranks[1 + 2 * i] - ranks[2 + 2 * i]) / pairs;
                AddScaled(centre, directions[i], weight);
            }
            NeuralNetwork champion = evaluated.OrderByDescending(n => n.FitnessScore).First();
            return CreatePopulation(evaluated.Count, champion);
        }

        private void FillDirection(NeuralNetwork network)
        {
            foreach (var matrix in network.NetworkWeights) FillGaussian(matrix);
            // The input layer's bias is unused by the forward pass.
            for (int i = 1; i < network.NetworkLayers.Count; i++) FillGaussian(network.NetworkLayers[i].LayerBias);
        }

        private void FillGaussian(Matrix<float> matrix)
        {
            for (int row = 0; row < matrix.RowCount; row++)
                for (int col = 0; col < matrix.ColumnCount; col++)
                    matrix[row, col] = (float)(Math.Sqrt(-2.0 * Math.Log(1.0 - random.NextDouble())) *
                        Math.Cos(2.0 * Math.PI * random.NextDouble()));
        }

        private static void AddScaled(NeuralNetwork target, NeuralNetwork direction, float scale)
        {
            for (int i = 0; i < target.NetworkWeights.Count; i++) AddScaled(target.NetworkWeights[i], direction.NetworkWeights[i], scale);
            for (int i = 1; i < target.NetworkLayers.Count; i++) AddScaled(target.NetworkLayers[i].LayerBias, direction.NetworkLayers[i].LayerBias, scale);
        }

        private static void AddScaled(Matrix<float> target, Matrix<float> direction, float scale)
        {
            for (int row = 0; row < target.RowCount; row++)
                for (int col = 0; col < target.ColumnCount; col++)
                    target[row, col] += scale * direction[row, col];
        }
    }
}
