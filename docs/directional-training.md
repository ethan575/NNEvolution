# Directional training experiment

The objective is target-directed movement, not a particular gait. There is no
reward for moving a leg just for the sake of moving it. Saved `.nn` files keep
the same input/output dimensions; keep a backup of an existing model before
experimenting. The scoring and generation definition have changed, so old
fitness numbers are not comparable with new ones.

## Run

1. Load a creature, and optionally a compatible saved brain. In Simulation >
   Sim Settings, leave **Use experimental ES (next run)** unchecked for the
   improved evolutionary trainer, or check it for ES. Select it before Tab;
   changing it during a run only affects the next run. A network can only be
   loaded before the run starts.
2. Press Tab. Each generation now evaluates all 50 candidates on three complete
   20-second schedules, resetting the body between schedules. The displayed
   fitness is the mean across schedules. This roughly triples the physics work
   per generation. All candidates in each schedule see the same target; don't
   move it manually during comparisons.
3. The best network from the latest completed generation can be saved with
   Ctrl+S. Keep separate saves for each experiment. The saved file is a neural
   network, not an ES optimizer checkpoint: loading it starts a new optimizer.
4. Compact generation logs are written to `SAVES/logs`. They include mode,
   schedule bank, score, and for the best candidate each schedule's distance,
   stationary time (horizontal speed below 0.05 units/s), phase start offset,
   progress, arrival and joint actual/commanded absolute angular movement in
   radians. The latter two are integrals, not net angles or forces. High command
   with little actual motion can indicate a blocked or limited joint, though it
   is not conclusive on its own.

Target schedules use seed 20261119 for reproducible task sequences across new
scenes, with three schedules per bank and a new bank every ten generations.
Evolution and ES have separate random variation, so repeat experiments; use the
same creature, initial brain, simulation speed and number of evaluated physics
steps. Rotated banks are new training tasks, not an independent holdout test.
Inspect per-schedule outcomes, not just the best graph value. Manual target input
changes the evaluation and invalidates comparisons. Directional progress measures
movement towards the live target; moving the target alone gives no progress.

## Scoring

Each phase rewards a blend of final and time-averaged relative progress (each
clamped to [-1, 1]), plus a 2-point arrival bonus when the creature crosses into
the arrival radius. A phase starting inside the radius does not get a free
arrival. Progress is measured incrementally against the live target, so target
motion by itself is not progress. Short target approaches still earn an arrival
bonus, but returning to the start reduces the progress reward. The separate time
objective remains; the weights in this checkout are 1 for following, 0 for
energy and 0.5 for arrival time.

## ES mode

For population 50, the ES generation contains the centre, 24 mirrored pairs,
and one copy of the prior generation's best. Updates use tied ranks of the
paired candidates; the centre and champion are evaluated but not used as gradient
samples. ES is experimental: the fixed noise and learning rates are not tuned
for every saved network, and no guarantee of convergence is implied. The
standard trainer now allows elite networks to produce offspring, retaining
unchanged elites and random immigrants.

## Checks

On Windows with the .NET 9 SDK, run:

```
dotnet build "3D Engine.csproj"
dotnet run --project Tests/TrainingChecks.csproj
```

Then run both modes with a real creature. Watch for exceptions on loading,
three schedule resets, generation changes, and Ctrl+S/reloading. Check that a
stationary creature gets no free arrival when a phase starts inside the radius,
that progress falls when it moves away, and that motor commands and observed
joint movement are sensible. Compare several independent runs and target banks;
there is no evidence yet that either mode reliably follows targets in physics.
