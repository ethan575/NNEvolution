using _3D_Engine.Classes.Data;
using _3D_Engine.Classes.NeuralNet;
using _3D_Engine.Classes.Objects;
using _3D_Engine.Classes.physics;
using _3D_Engine.Classes.Ragdoll;
using _3D_Engine.Classes.Signletons;
using _3D_Engine.Classes.UI;
using Jitter2;
using Jitter2.Collision.Shapes;
using Jitter2.Dynamics;
using Jitter2.LinearMath;
using Keys = OpenTK.Windowing.GraphicsLibraryFramework.Keys;
using Vector3 = OpenTK.Mathematics.Vector3;

namespace _3D_Engine.Classes.Scenes
{
    public class SimulationScene : Scene
    {
        private const float GenerationDuration = 20f;
        private const int TargetPhasesPerGeneration = 3;
        private const float TargetFloorY = -9f;

        // Target ring. Roughly the distance a walker can cover in one phase
        // (20 s / 3 phases = 6.67 s), so arrivals are actually achievable.
        private const float TargetRingMinRadius = 24f;
        private const float TargetRingMaxRadius = 36f;
        private const float MaxTargetRingExtent = 52f; // keep targets on the floor

        // The cube model is drawn at half scale so collider is built at half size 
        private const float TargetCubeColliderSize = 0.5f;

        Game game;

        PhysicsObject floor;

        // jitter physics world
        List<HeadlessSimulationScene> AllSimWorlds = new List<HeadlessSimulationScene>();
        World ForegroundWorld = new World();
        // Separate world for the target marker so no creature can collide with it. It is
        // stepped so the kinematic marker actually moves when a velocity is applied;
        // kinematic bodies are only integrated by World.Step.
        World TargetWorld = CreateTargetWorld();

        Shader shader;
        PhysicsServer physicsServer;

        RagdollBody ForegroundBody;

        PhysicsObject TargetCube;

        bool isFirstSimulationClick = true;
        bool brainLoadedFromFile = false;

        // simulation stuff
        bool isSimulationRunning = false;
        int GenNumber = 0;
        int populationSize = 50;
        RagdollBody LastLoadedCreature;
        private bool backgroundPopulationHidden = false;
        Generation currentGeneration = new Generation();
        string logFileName;
        public static int simSpeedMultiplier = 1;
        float dtAfterSimSpeed;
        // Repeatable schedule sequence lets ES and evolution be compared on the same tasks.
        private const int TargetScheduleSeed = 20261119;
        private readonly Random rng = new Random(TargetScheduleSeed);

        private int StepsPerFrame;

        private int currentPhaseIndex = 0;
        private readonly JVector[] phaseTargets = new JVector[TargetPhasesPerGeneration];

        private TargetScheduleBank? activeBank;
        private int episodeIndex;
        private float[] episodeFitnessSums = Array.Empty<float>();
        private string[] episodeDiagnostics = Array.Empty<string>();
        private NeuralNetwork? bestCompletedNetwork;
        private EvolutionStrategy? evolutionStrategy;
        public bool useEvolutionStrategy;

        public static NeuralNetwork BestNN;
        public static RagdollBody BestBody;


        public SimulationScene(Game game) : base(game)
        {
            shader = game.shader;
            this.game = game;

            physicsServer = new PhysicsServer();

            logFileName = $"{DateTime.Now.ToString().Replace(":", "-").Replace("/", "-").Replace(" ", "_")}_training.log";

            createScene();
        }

        public override void Update(float dt)
        {
            ApplyTargetInput(dt);

            if (isSimulationRunning && PhysicsServer.AllowedWorldStep)
            {
                int steps = simSpeedMultiplier == 1 ? 1 : simSpeedMultiplier;
                float stepDt = simSpeedMultiplier == 1
                    ? MathF.Min(dt, 1f / 30f)
                    : 1f / 60f;

                for (int step = 0; step < steps; step++)
                {
                    currentGeneration.ActiveTimeLeft -= stepDt;
                    UiManager.UiTexts["Generation Time left"] = Convert.ToString(
                        MathF.Truncate(MathF.Max(0f, currentGeneration.ActiveTimeLeft)));

                    if (currentGeneration.ActiveTimeLeft <= 0f)
                    {
                        FinishEpisode();
                        break; // render & keep window responsive between generations
                    }

                    float elapsed = GenerationDuration - currentGeneration.ActiveTimeLeft;
                    float phaseDuration = GenerationDuration / TargetPhasesPerGeneration;
                    int desiredPhase = Math.Clamp((int)(elapsed / phaseDuration), 0, TargetPhasesPerGeneration - 1);

                    if (desiredPhase != currentPhaseIndex)
                    {
                        currentPhaseIndex = desiredPhase;
                        JVector nextTarget = phaseTargets[currentPhaseIndex];
                        SetTargetCubePosition(nextTarget);
                        foreach (var scene in AllSimWorlds)
                        {
                            scene.ragdollBody.StartTargetPhase(nextTarget);
                        }
                    }

                    // Advance the target marker. Kinematic bodies are only integrated by
                    // World.Step so without this its velocity would never become movement
                    TargetWorld.Step(stepDt);

                    JVector liveTargetPos = TargetCube.Rbody.Position;
                    Parallel.For(0, AllSimWorlds.Count, i =>
                    {
                        var scene = AllSimWorlds[i];
                        scene.ragdollBody.AdvanceSimulationClock(stepDt);
                        scene.ragdollBody.TargetPosition = liveTargetPos;
                        var inputM = scene.ragdollBody.GetBrainInputMatrix();
                        scene.ragdollBody.BrainNNFF(inputM);
                        scene.world.Step(stepDt);
                        scene.ragdollBody.ObserveSimulationStep(stepDt, liveTargetPos);
                    });
                }

                // Sync visual transforms (floor, TargetCube) once at the end of the frame on the main thread
                foreach (var obj in AllPhysicsObjects)
                {
                    obj.Update(dt);
                }
            }
            else
            {
                physicsServer.Update(dt, AllSimWorlds, ForegroundWorld);
                AllSimWorlds.ForEach(s => s.ragdollBody.ResetAngularVelocities());

                // Before a run starts there is no generation loop, so the target gets its
                // own step and the arrow keys work while you are setting up.
                if (isFirstSimulationClick && PhysicsServer.AllowedWorldStep)
                {
                    TargetWorld.Step(MathF.Min(dt, 1f / 60f));
                }
            }



            if (game.KeyboardState.IsKeyPressed(Keys.Escape))
            {
                SceneManager.LoadScene(new BuildScene(game));
                UiManager.ResetSimGraphs();
                return;
            }

            if (game.KeyboardState.IsKeyPressed(Keys.F))
            {
                simSpeedMultiplier = simSpeedMultiplier == 1 ? 10 : (simSpeedMultiplier == 10 ? 30 : 1);
                game.VSync = simSpeedMultiplier == 1
                    ? OpenTK.Windowing.Common.VSyncMode.On
                    : OpenTK.Windowing.Common.VSyncMode.Off;
            }

            if (game.KeyboardState.IsKeyDown(Keys.LeftControl) && game.keyboardState.IsKeyPressed(Keys.N))
            {
                LoadRagdoll();
            }

            if (game.KeyboardState.IsKeyDown(Keys.LeftControl) && game.keyboardState.IsKeyPressed(Keys.S))
            {
                saveBestNN();
            }

            // opening NN file
            if (isFirstSimulationClick && game.KeyboardState.IsKeyDown(Keys.LeftControl) && game.keyboardState.IsKeyPressed(Keys.O))
            {
                LoadNNFile();
            }

            if (game.KeyboardState.IsKeyPressed(Keys.Tab))
            {
                SimStart();
            }

            if (game.KeyboardState.IsKeyPressed(Keys.P))
            {
                for (int i = 0; i < AllSimWorlds.Count; i++)
                {
                    var scene = AllSimWorlds[i];
                    var com = scene.ragdollBody.COMPosition;
                    Console.WriteLine(
                        $"World {i}: bodies={scene.world.RigidBodies.Count} " +
                        $"COM=({com.X:F2}, {com.Y:F2}, {com.Z:F2}) " +
                        $"vel={scene.ragdollBody.BodyVelocity.Length():F2}");
                }
            }

            if (game.KeyboardState.IsKeyPressed(Keys.H))
            {
                for (int i = 1; i < AllSimWorlds.Count; i++)
                {
                    var scene = AllSimWorlds[i];
                    foreach (Bone bone in scene.ragdollBody.Bones)
                    {
                        bone.Visual.visible = backgroundPopulationHidden;
                    }
                }
                backgroundPopulationHidden = !backgroundPopulationHidden;
            }

        }

        private static World CreateTargetWorld()
        {
            World world = new World();
            world.AllowDeactivation = false;
            return world;
        }


        private void ApplyTargetInput(float dt)
        {
            if (TargetCube == null)
            {
                return;
            }

            float u = 1.5f;
            Vector3 v = Vector3.Zero;

            if (game.KeyboardState.IsKeyDown(Keys.W)) v += Vector3.UnitZ * u;
            if (game.KeyboardState.IsKeyDown(Keys.S)) v -= Vector3.UnitZ * u;
            if (game.KeyboardState.IsKeyDown(Keys.A)) v -= Vector3.UnitX * u;
            if (game.KeyboardState.IsKeyDown(Keys.D)) v += Vector3.UnitX * u;

            TargetCube.setVelocity(v);
        }

        public override void OnFrameRender(float dt)
        {
            if (isFirstSimulationClick)
            {
                ForegroundBody?.Update(dt);
            }
            else
            {
                foreach (var scene in AllSimWorlds)
                {
                    scene.ragdollBody.Update(dt);
                }
            }

            foreach (var entity in SceneManager.RenderedEntities)
            {
                entity.Draw();
            }
        }

        public override void createScene()
        {
            base.createScene();

            float[] floorVertex = ModelImporter.LoadModel("models/Raw/floor.stl");
            float[] cubeVertex = ModelImporter.LoadModel("models/Raw/cube.stl");

            RigidBody floorRB = ForegroundWorld.CreateRigidBody();
            floorRB.AddShape(new BoxShape(new JVector(120, 1f, 120)));
            floorRB.MotionType = MotionType.Static;
            floor = new PhysicsObject("floor", shader, floorVertex, this, game, floorRB, new Vector3(1, 1, 1));
            floor.Scale(6, 0.5f, 6);
            floor.setPosition(new Vector3(0, -10, 0));

            // The target marker lives in its own world. It used to share ForegroundWorld
            // with the creatures, which meant the foreground creature (the one whose score
            // was "the elite") could physically shove or block the target, and every other
            // creature then steered at the moved cube.
            RigidBody RB1 = TargetWorld.CreateRigidBody();
            RB1.SetMassInertia(20);
            RB1.AddShape(new BoxShape(TargetCubeColliderSize));
            // Kinematic, not static: PhysicsObject.setVelocity writes Rbody.Velocity, and
            // Jitter throws InvalidOperationException for static bodies ("Can not set
            // velocity for static objects"). Kinematic lets the marker move freely and
            // respond to the arrow keys, while staying immune to gravity and to being
            // pushed by creatures.
            RB1.MotionType = MotionType.Kinematic;
            RB1.AffectedByGravity = false;
            // Damping is applied to kinematic bodies too, so near-zero keeps the target at
            // whatever speed it is given. The values are Jitter's defaults, made explicit.
            RB1.Damping = (0.002f, 0.005f);
            TargetCube = new PhysicsObject("convex1", shader, cubeVertex, this, game, RB1, new Vector3(0, 1, 0));
            TargetCube.Scale(3);
            // Note: the .stl is scaled 2x smaller than its collider, so the marker's visual
            // size stays what it always was on screen; only the collision extent changed.
            TargetCube.setMass(20f);
            TargetCube.setObeyGravity(false);
            TargetCube.Scale(0.25f);
            TargetCube.setPosition(5f, TargetFloorY, 35f);

            IsReady = true;
            PhysicsServer.AllowedWorldStep = false;
            UiManager.UiMode = UiTypes.Simulation;
            SimulationProperties.simulationScene = this;
        }

        public override void destroyScene()
        {
            IsReady = false;
            game.VSync = OpenTK.Windowing.Common.VSyncMode.On;

            foreach (var entity in new List<WorldObject>(SceneManager.RenderedEntities))
            {
                entity.Destroy();
            }

            foreach (var sim in AllSimWorlds)
            {
                if (sim.world != ForegroundWorld)
                {
                    sim.world.Clear();
                    sim.world.Dispose();
                }
            }
            AllSimWorlds.Clear();

            ForegroundWorld.Clear();
            ForegroundWorld.Dispose();

            TargetWorld.Clear();
            TargetWorld.Dispose();

            SceneManager.CurrentScene?.AllPhysicsObjects.Clear();
        }

        private void FinishEpisode()
        {
            for (int i = 0; i < AllSimWorlds.Count; i++)
            {
                var body = AllSimWorlds[i].ragdollBody;
                body.EndOfGenerationTasks();
                float fitness = FitnessEval.EvaluateFitness(body);
                if (!float.IsFinite(fitness)) fitness = -1_000_000f;
                episodeFitnessSums[i] += fitness;
                string phases = string.Join(", ", Enumerable.Range(0, body.PhaseProgressMeters.Count)
                    .Select(p => $"{body.PhaseProgressMeters[p]:F2}/{body.PhaseStartDistances[p]:F2}m " +
                        $"mean={body.PhaseMeanProgress[p]:F2} arrived={body.PhaseArrivals[p]} " +
                        $"direction=({body.PhaseTargetOffsets[p].X:F1},{body.PhaseTargetOffsets[p].Z:F1})"));
                string joints = string.Join(", ", Enumerable.Range(0, body.JointMovementRadians.Length)
                    .Select(j => $"{j}:actual={body.JointMovementRadians[j]:F1}rad command={body.JointCommandRadians[j]:F1}rad"));
                episodeDiagnostics[i] += $"  schedule {episodeIndex + 1}: fitness={fitness:F2}, " +
                    $"distance={body.DistanceTravelled:F2}m, stationary={body.StationarySeconds:F1}s; " +
                    $"phases [{phases}]; joints [{joints}]\n";
            }

            episodeIndex++;
            if (episodeIndex < TargetScheduleBank.SchedulesPerBank)
            {
                foreach (var scene in AllSimWorlds) scene.ragdollBody.reset();
                currentGeneration.ActiveTimeLeft = GenerationDuration;
                initializeGenTargetSchedule();
                return;
            }
            PrepareEndGeneration();
        }

        public void PrepareEndGeneration()
        {
            for (int i = 0; i < AllSimWorlds.Count; i++)
                currentGeneration.Population[i].FitnessScore = episodeFitnessSums[i] / TargetScheduleBank.SchedulesPerBank;

            int bestIndex = Enumerable.Range(0, currentGeneration.Population.Count)
                .OrderByDescending(i => currentGeneration.Population[i].FitnessScore).First();

            float best = currentGeneration.Population[bestIndex].FitnessScore;
            float average = currentGeneration.Population.Average(n => n.FitnessScore);

            bestCompletedNetwork = currentGeneration.Population[bestIndex].Copy();
            UiManager.UiTexts["BestFitness"] = $"{best:F2}";
            UiManager.UiTexts["AverageFitness"] = $"{average:F2}";
            UiManager.FitnessGraphValues.Add(best);
            UiManager.AvgFitnessGraphValues.Add(average);

            SimulationScene.BestNN = bestCompletedNetwork;
            SimulationScene.BestBody = ForegroundBody;

            string log = $"Generation {GenNumber} - mode={(useEvolutionStrategy ? "ES" : "evolution")}, " +
                $"bank={activeBank?.BankId}, scheduleSeed={TargetScheduleSeed}, best={best:F2}, average={average:F2}\n" + episodeDiagnostics[bestIndex];
            TextLogSave.AppendToTextLog(log, $"SAVES/logs/{logFileName}");

            if (useEvolutionStrategy && evolutionStrategy != null)
            {
                currentGeneration = evolutionStrategy.Evolve(currentGeneration.Population);
                NNTrainer.CountEvaluatedGeneration();
            }
            else
            {
                currentGeneration = NNTrainer.EvolveGeneration(currentGeneration.Population);
            }
            for (int i = 0; i < AllSimWorlds.Count; i++)
                AllSimWorlds[i].ragdollBody.SetBrain(currentGeneration.Population[i]);

            if (UiManager.FitnessGraphValues.Count > 50)
            {
                UiManager.FitnessGraphValues.RemoveAt(0);
                UiManager.AvgFitnessGraphValues.RemoveAt(0);
            }

            StartNextGeneration();
        }

        public void StartNextGeneration()
        {
            GenNumber++;
            episodeIndex = 0;
            episodeFitnessSums = new float[AllSimWorlds.Count];
            episodeDiagnostics = new string[AllSimWorlds.Count];
            currentGeneration.ActiveTimeLeft = GenerationDuration;
            UiManager.UiTexts["Generation"] = $"{GenNumber}";

            AllSimWorlds.ForEach(scene =>
            {
                scene.ragdollBody.reset();
            });

            initializeGenTargetSchedule();
        }

        private void initializeGenTargetSchedule()
        {
            JVector centre = ForegroundBody != null
                ? ForegroundBody.initialConfig.COMPosition
                : JVector.Zero;

            // Scores are only comparable between generations if the task is comparable
            // A bank of fixed schedules is pinned for a few generations and then rotated.
            TargetScheduleBank bank = NNTrainer.NextScheduleBank(activeBank, BuildTargetScheduleBank);
            activeBank = bank;
            JVector[] schedule = bank.Schedules[episodeIndex];
            UiManager.UiTexts["Schedule"] = $"{episodeIndex + 1}/{bank.Schedules.Length}";
            UiManager.UiTexts["Training mode"] = useEvolutionStrategy ? "ES" : "Evolution";

            JVector[] resolvedTargets = ResolveTargets(centre, schedule);

            for (int i = 0; i < TargetPhasesPerGeneration; i++)
            {
                phaseTargets[i] = resolvedTargets[i];
            }

            currentPhaseIndex = 0;
            SetTargetCubePosition(phaseTargets[0]);

            foreach (var scene in AllSimWorlds)
            {
                scene.ragdollBody.StartTargetPhase(phaseTargets[0]);
            }
        }


        // Build a bank of schedules as offsets from the spawn point

        private JVector[][] BuildTargetScheduleBank()
        {
            JVector[][] schedules = new JVector[TargetScheduleBank.SchedulesPerBank][];

            for (int s = 0; s < schedules.Length; s++)
            {
                schedules[s] = new JVector[TargetPhasesPerGeneration];

                float baseAngle = rng.NextSingle() * MathF.PI * 2f;
                float[] angles = new float[TargetPhasesPerGeneration];
                for (int i = 0; i < TargetPhasesPerGeneration; i++)
                {
                    angles[i] = baseAngle + i * (MathF.PI * 2f / TargetPhasesPerGeneration);
                }

                for (int i = angles.Length - 1; i > 0; i--)
                {
                    int j = rng.Next(i + 1);
                    (angles[i], angles[j]) = (angles[j], angles[i]);
                }

                for (int i = 0; i < TargetPhasesPerGeneration; i++)
                {
                    float radius = TargetRingMinRadius
                        + rng.NextSingle() * (TargetRingMaxRadius - TargetRingMinRadius);

                    schedules[s][i] = new JVector(MathF.Cos(angles[i]), 0f, MathF.Sin(angles[i])) * radius;
                }
            }

            return schedules;
        }

        private static JVector[] ResolveTargets(JVector centre, JVector[] offsets)
        {
            float maxOffset = MaxTargetRingExtent - MathF.Max(MathF.Abs(centre.X), MathF.Abs(centre.Z));
            if (maxOffset < 1f) maxOffset = 1f;

            JVector[] resolved = new JVector[offsets.Length];
            for (int i = 0; i < offsets.Length; i++)
            {
                JVector offset = offsets[i];
                if (offset.Length() > maxOffset)
                {
                    offset *= maxOffset / offset.Length();
                }

                resolved[i] = new JVector(centre.X + offset.X, TargetFloorY, centre.Z + offset.Z);
            }

            return resolved;
        }

        private void SetTargetCubePosition(JVector pos)
        {
            // Teleport the marker to the scheduled point and stop it dead, so each phase
            // starts from the same state. It stays kinematic and is teleported rather than
            // allowed to wander, so it can never drift off the point that is scored, and
            // creatures still cannot push it.
            TargetCube.Rbody.MotionType = MotionType.Kinematic;
            TargetCube.setPosition(pos.X, pos.Y, pos.Z);
            TargetCube.setVelocity(Vector3.Zero);
            TargetCube.Rbody.AngularVelocity = JVector.Zero;
        }

        public void LoadRagdoll()
        {
            if (!isFirstSimulationClick)
            {
                MessageBox.Show("Simulation is already running. Return to BuildScene (Esc) and re-enter to load a different creature.", "Info", MessageBoxButtons.OK);
            }
            else
            {
                using (var dialog = new OpenFileDialog())
                {
                    dialog.Filter = "Creature File (*.creature)|*.creature";
                    dialog.Title = "Select a creature file";
                    if (dialog.ShowDialog() == DialogResult.OK)
                    {
                        string filePath = dialog.FileName;

                        if (ForegroundBody != null)
                        {
                            foreach (var b in ForegroundBody.Bones)
                            {
                                b.Visual?.Destroy();
                                ForegroundWorld.Remove(b.RB);
                            }
                            foreach (var j in ForegroundBody.Joints)
                            {
                                j.destroy();
                            }
                            AllSimWorlds.Clear();
                        }

                        LastLoadedCreature = BuilderSaveReadWrite.BuilderLoadFile(filePath, ForegroundWorld, shader, this);
                        ForegroundBody = LastLoadedCreature;
                        ForegroundBody.initialPos = ForegroundBody.initialConfig.COMPosition;
                        brainLoadedFromFile = false;

                        AllSimWorlds.Add(new HeadlessSimulationScene(ForegroundWorld, ForegroundBody));
                    }
                }
            }
        }

        public void LoadRagdoll(string FilePath)
        {
            if (!isFirstSimulationClick)
            {
                MessageBox.Show("Simulation is already running. Return to BuildScene (Esc) and re-enter to load a different creature.", "Info", MessageBoxButtons.OK);
            }
            else
            {
                if (ForegroundBody != null)
                {
                    foreach (var b in ForegroundBody.Bones)
                    {
                        b.Visual?.Destroy();
                        ForegroundWorld.Remove(b.RB);
                    }
                    foreach (var j in ForegroundBody.Joints)
                    {
                        j.destroy();
                    }
                    AllSimWorlds.Clear();
                }

                LastLoadedCreature = BuilderSaveReadWrite.BuilderLoadFile(FilePath, ForegroundWorld, shader, this);
                ForegroundBody = LastLoadedCreature;
                ForegroundBody.initialPos = ForegroundBody.initialConfig.COMPosition;
                brainLoadedFromFile = false;

                AllSimWorlds.Add(new HeadlessSimulationScene(ForegroundWorld, ForegroundBody));
            }   
        }

        public void LoadNNFile()
        {
            bool wasAllowed = PhysicsServer.AllowedWorldStep;
            PhysicsServer.AllowedWorldStep = false;
            using (var dialog = new OpenFileDialog())
            {
                dialog.Title = "Open NN file";
                dialog.Filter = "NN File (*.nn)|*.nn";
                dialog.DefaultExt = "nn";
                dialog.AddExtension = true;
                dialog.InitialDirectory = System.IO.Directory.GetCurrentDirectory();

                if (dialog.ShowDialog() == DialogResult.OK)
                {
                    string SavePath = dialog.FileName;

                    try
                    {
                        NeuralNetwork loaded = NNSaveLoad.LoadNeuralNetwork(SavePath);

                        if (ForegroundBody != null)
                        {
                            ForegroundBody.SetBrain(loaded);
                            brainLoadedFromFile = true;

                            if (AllSimWorlds.Count > 1)
                            {
                                currentGeneration.Population = new List<NeuralNetwork>(AllSimWorlds.Count) { loaded };
                                for (int i = 1; i < AllSimWorlds.Count; i++)
                                {
                                    NeuralNetwork variant = NNTrainer.CreateMutatedVariant(loaded);
                                    AllSimWorlds[i].ragdollBody.SetBrain(variant);
                                    currentGeneration.Population.Add(variant);
                                }
                            }
                            else
                            {
                                currentGeneration.Population = new List<NeuralNetwork> { loaded };
                            }

                            Console.WriteLine("Neural Network loaded successfully.");
                        }
                        else
                        {
                            MessageBox.Show("There is no body to attach a brain to.", "Error", MessageBoxButtons.OK);
                        }
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"Failed to load neural network: {ex.Message}", "Error", MessageBoxButtons.OK);
                    }
                }
            }
            PhysicsServer.AllowedWorldStep = wasAllowed;
        }

        public void LoadNNFile(string filePath)
        {
            bool wasAllowed = PhysicsServer.AllowedWorldStep;
            PhysicsServer.AllowedWorldStep = false;

            try
            {
                NeuralNetwork loaded = NNSaveLoad.LoadNeuralNetwork(filePath);

                if (ForegroundBody != null)
                {
                    ForegroundBody.SetBrain(loaded);
                    brainLoadedFromFile = true;

                    if (AllSimWorlds.Count > 1)
                    {
                        currentGeneration.Population = new List<NeuralNetwork>(AllSimWorlds.Count) { loaded };
                        for (int i = 1; i < AllSimWorlds.Count; i++)
                        {
                            NeuralNetwork variant = NNTrainer.CreateMutatedVariant(loaded);
                            AllSimWorlds[i].ragdollBody.SetBrain(variant);
                            currentGeneration.Population.Add(variant);
                        }
                    }
                    else
                    {
                        currentGeneration.Population = new List<NeuralNetwork> { loaded };
                    }

                    Console.WriteLine("Neural Network loaded successfully.");
                }
                else
                {
                    MessageBox.Show("There is no body to attach a brain to.", "Error", MessageBoxButtons.OK);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to load neural network: {ex.Message}", "Error", MessageBoxButtons.OK);
            }


            PhysicsServer.AllowedWorldStep = wasAllowed;
        }

        public void saveBestNN()
        {
            if (currentGeneration.Population != null && currentGeneration.Population.Count > 0)
            {
                NeuralNetwork NN = bestCompletedNetwork ?? currentGeneration.Population.OrderByDescending(nn => nn.FitnessScore).First();

                bool wasAllowed = PhysicsServer.AllowedWorldStep;
                PhysicsServer.AllowedWorldStep = false;
                using (var dialog = new SaveFileDialog())
                {
                    dialog.Title = "Save NN as";
                    dialog.Filter = "NN File (*.nn)|*.nn";
                    dialog.DefaultExt = "nn";
                    dialog.AddExtension = true;
                    dialog.InitialDirectory = System.IO.Directory.GetCurrentDirectory();

                    if (dialog.ShowDialog() == DialogResult.OK)
                    {
                        string SavePath = dialog.FileName;
                        NNSaveLoad.SaveNeuralNetwork(NN, SavePath);
                        Console.WriteLine("Neural Network saved successfully.");
                    }
                }
                PhysicsServer.AllowedWorldStep = wasAllowed;
            }
        }

        public void SimStart()
        {
            if (LastLoadedCreature == null)
            {
                MessageBox.Show("No creature loaded. Please load a creature first.", "Error", MessageBoxButtons.OK);
                return;
            }
            else if (ForegroundBody.Brain == null)
            {
                int inputCount = ForegroundBody.RequiredInputCount;
                int hiddenSize = Math.Max(16, inputCount);
                NeuralNetwork newNN = new NeuralNetwork(new int[] { inputCount, hiddenSize, 16, ForegroundBody.Joints.Count });
                ForegroundBody.SetBrain(newNN);
            }

            if (isFirstSimulationClick && LastLoadedCreature != null)
            {
                isFirstSimulationClick = false;
                PhysicsServer.AllowedWorldStep = true;
                // Clone constraints from the saved pose, not a pose that may have
                // drifted while the simulation was waiting to start.
                ForegroundBody.reset();
                ForegroundBody.initialPos = ForegroundBody.initialConfig.COMPosition;

                currentGeneration = new Generation(new List<NeuralNetwork>());
                currentGeneration.ActiveTimeLeft = GenerationDuration;
                currentGeneration.Population.Add(ForegroundBody.Brain);

                for (int i = 0; i < populationSize - 1; i++) // '-1' because the first one is foreground
                {
                    var newWorld = new World();

                    RigidBody floorRB = newWorld.CreateRigidBody();
                    floorRB.AddShape(new BoxShape(new JVector(120, 1f, 120)));
                    floorRB.MotionType = MotionType.Static;
                    floorRB.Position = new JVector(0, -10, 0);

                    RagdollBody newBody = LastLoadedCreature.Clone(newWorld);
                    NeuralNetwork bgBrain = brainLoadedFromFile
                        ? NNTrainer.CreateMutatedVariant(ForegroundBody.Brain)
                        : new NeuralNetwork(ForegroundBody.Brain.LayerDims);
                    newBody.SetBrain(bgBrain);
                    newBody.initialPos = newBody.initialConfig.COMPosition;

                    currentGeneration.Population.Add(bgBrain);
                    AllSimWorlds.Add(new HeadlessSimulationScene(newWorld, newBody));
                }

                AllSimWorlds.ForEach(scene => scene.ragdollBody.Joints.ForEach(joint => joint.Visual.visible = false));
                AllSimWorlds.ForEach(scene => scene.ragdollBody.Bones.ForEach(bone => bone.Visual.visible = true));

                useEvolutionStrategy = UiManager.UseEvolutionStrategy;
                if (useEvolutionStrategy)
                {
                    evolutionStrategy = new EvolutionStrategy(ForegroundBody.Brain);
                    currentGeneration = evolutionStrategy.CreatePopulation(populationSize, null);
                    for (int i = 0; i < AllSimWorlds.Count; i++)
                        AllSimWorlds[i].ragdollBody.SetBrain(currentGeneration.Population[i]);
                }
                episodeFitnessSums = new float[AllSimWorlds.Count];
                episodeDiagnostics = new string[AllSimWorlds.Count];
                episodeIndex = 0;
                initializeGenTargetSchedule();
                isSimulationRunning = true;
            }
        }


    }
}
