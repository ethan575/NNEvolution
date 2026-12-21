using MathNet.Numerics.LinearAlgebra;

namespace _3D_Engine.Classes.NeuralNet
{
    // αβγθλωΣΔ
    /* 
    fundamental functioning of ES
    
    A set of weight/biases (θ)
    score function f(θ) 
    running sim with θ weights, need values for θ that maximise f(θ)

    Fundamentally
    move random direction favour those with a more posotive score
    start walking in direction that fitness increases

    a "centre" NN is the mean of the genration
    we move weights/biases closer to the creatures that have higher fitness

     */

    public class EvolutionStrategy
    {
        private const float NoiseScale = 0.10f; // amount of noise added to we
        private const float LearningRate = 0.08f;
        private readonly Random random = new Random();
        private NeuralNetwork centre;
        private readonly List<NeuralNetwork> directions = new List<NeuralNetwork>();

        public EvolutionStrategy(NeuralNetwork initial)
        {
            centre = initial.Copy();
        }

        public Generation CreatePopulation(int count, NeuralNetwork? bestNN)
        {
            if (count < 3) 
                throw new ArgumentException("ES needs at least three creatures");

            directions.Clear();
            var population = new List<NeuralNetwork>(count) { centre.Copy() };
            int pairs = (count - 1) / 2; // pair of parents

            for (int i = 0; i < pairs; i++)
            {
                NeuralNetwork direction = centre.Copy();

                // random noise added to centre network
                FillDirection(direction);
                directions.Add(direction);

                NeuralNetwork plusNN = centre.Copy();
                NeuralNetwork minusNN = centre.Copy();

                // move weights/bias in direction by a scale
                AddScaledNN(plusNN, direction, NoiseScale);
                AddScaledNN(minusNN, direction, -NoiseScale);

                population.Add(plusNN);
                population.Add(minusNN);
            }
            // For even population evaluate last generation best on the current bank
            if (population.Count < count) 
                population.Add((bestNN ?? centre).Copy());

            return new Generation(population);
        }

        public Generation Evolve(List<NeuralNetwork> evaluated)
        {
            int pairs = directions.Count;
            if (evaluated.Count < 1 + 2 * pairs || pairs == 0)
                throw new InvalidOperationException("ES population does not match its random moves.");

            // Only mirrored samples contribute to the update ties get the same rank
            // otherwise a completely flat objective would cause drift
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
                AddScaledNN(centre, directions[i], weight);
            }
            NeuralNetwork champion = evaluated.OrderByDescending(n => n.FitnessScore).First();
            return CreatePopulation(evaluated.Count, champion);
        }

        private void FillDirection(NeuralNetwork network)
        {
            foreach (var matrix in network.NetworkWeights) 
                FillGaussian(matrix);

            // The input layer bias is unused by the forward pass
            for (int i = 1; i < network.NetworkLayers.Count; i++) FillGaussian(network.NetworkLayers[i].LayerBias);
        }


        // simple gaussian function just applied to an entire matrix
        private void FillGaussian(Matrix<float> matrix)
        {
            for (int row = 0; row < matrix.RowCount; row++)
                for (int col = 0; col < matrix.ColumnCount; col++)

                    matrix[row, col] = (float)(Math.Sqrt(-2.0 * Math.Log(1.0 - random.NextDouble())) *
                        Math.Cos(2.0 * Math.PI * random.NextDouble()));
        }

        // call AddScaledMatrix on each bias/weight
        private static void AddScaledNN(NeuralNetwork target, NeuralNetwork direction, float scale)
        {
            for (int i = 0; i < target.NetworkWeights.Count; i++) 
                AddScaledMatrix(target.NetworkWeights[i], direction.NetworkWeights[i], scale);
            for (int i = 1; i < target.NetworkLayers.Count; i++) 
                AddScaledMatrix(target.NetworkLayers[i].LayerBias, direction.NetworkLayers[i].LayerBias, scale);
        }

        //move the weight/bias in the direction matrix by a factor scale
        private static void AddScaledMatrix(Matrix<float> target, Matrix<float> direction, float scale)
        {
            for (int row = 0; row < target.RowCount; row++)
                for (int col = 0; col < target.ColumnCount; col++)
                    target[row, col] += scale * direction[row, col];
        }
    }
}
