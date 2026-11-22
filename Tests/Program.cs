using _3D_Engine.Classes.NeuralNet;
using _3D_Engine.Classes.Ragdoll;

static void Check(bool value, string message)
{
    if (!value) throw new Exception(message);
}
static bool Near(float a, float b) => MathF.Abs(a - b) < 1e-5f;

// Directly exercise the real fitness function, including regression for a
// creature that visits the target briefly and then returns to its start.
var body = new RagdollBody(new List<Bone>(), new List<Joint>());
body.PhaseStartDistances.Add(10f);
body.PhaseProgressMeters.Add(0f);
body.PhaseMeanProgress.Add(0f);
body.PhaseArrivals.Add(false);
Check(Near(Objectives.EvalMultiPhaseTargetFollowing(body), 0f), "Still creature must not earn progress.");
body.PhaseProgressMeters[0] = 5f;
body.PhaseMeanProgress[0] = 0.25f;
Check(Near(Objectives.EvalMultiPhaseTargetFollowing(body), 0.375f), "Final and sustained progress should both count.");
body.PhaseArrivals[0] = true;
Check(Near(Objectives.EvalMultiPhaseTargetFollowing(body), 2.375f), "Arrival bonus should be applied once.");
body.PhaseProgressMeters[0] = -5f;
body.PhaseMeanProgress[0] = -0.25f;
body.PhaseArrivals[0] = false;
Check(Near(Objectives.EvalMultiPhaseTargetFollowing(body), -0.375f), "Moving away must have negative progress.");

var initial = new NeuralNetwork(new[] { 2, 3, 1 });
var original = initial.Copy();
var es = new EvolutionStrategy(initial);
var population = es.CreatePopulation(50, null).Population;
Check(population.Count == 50, "ES must preserve the population size.");
for (int pair = 0; pair < 24; pair++)
{
    for (int l = 0; l < initial.NetworkWeights.Count; l++)
    {
        var centre = initial.NetworkWeights[l];
        var plus = population[1 + 2 * pair].NetworkWeights[l];
        var minus = population[2 + 2 * pair].NetworkWeights[l];
        for (int r = 0; r < centre.RowCount; r++)
            for (int c = 0; c < centre.ColumnCount; c++)
                Check(Near(plus[r, c] + minus[r, c], 2f * centre[r, c]), "ES perturbations must be mirrored.");
    }
}
foreach (var network in population) network.FitnessScore = 1f;
var next = es.Evolve(population).Population;
for (int l = 0; l < original.NetworkWeights.Count; l++)
    for (int r = 0; r < original.NetworkWeights[l].RowCount; r++)
        for (int c = 0; c < original.NetworkWeights[l].ColumnCount; c++)
            Check(Near(next[0].NetworkWeights[l][r, c], original.NetworkWeights[l][r, c]), "Tied ES fitness must not drift.");

// A synthetic monotonic objective must move the centre in its improving direction.
foreach (var network in next) network.FitnessScore = network.NetworkWeights[0][0, 0];
float before = next[0].NetworkWeights[0][0, 0];
var improved = es.Evolve(next).Population;
Check(improved[0].NetworkWeights[0][0, 0] > before, "Mirrored ES update should move toward higher fitness.");

var smallPopulation = Enumerable.Range(0, 4).Select(_ => initial.Copy()).ToList();
var evolved = NNTrainer.EvolveGeneration(smallPopulation);
Check(evolved.Population.Count == 4, "Evolution must preserve the population size.");
Check(evolved.Population.All(n => !smallPopulation.Contains(n)), "Offspring must be independent copies.");
Console.WriteLine("Training checks passed.");
