using _3D_Engine.Classes.Data;
using _3D_Engine.Classes.NeuralNet;
using _3D_Engine.Classes.Objects;
using _3D_Engine.Classes.physics;
using _3D_Engine.Classes.Ragdoll;
using Jitter2;
using Jitter2.Collision.Shapes;
using Jitter2.Dynamics;
using Jitter2.LinearMath;
using Keys = OpenTK.Windowing.GraphicsLibraryFramework.Keys;
using Vector3 = OpenTK.Mathematics.Vector3;

namespace _3D_Engine.Classes.Scenes
{
    public class TestScene : Scene
    {
        Game game;
        Shader shader;

        PhysicsObject floor;
        PhysicsObject TargetCube;

        // Creature and floor physics
        World world = new World();
        List<HeadlessSimulationScene> worlds = new List<HeadlessSimulationScene>();

        // The target has its own world so the creature cannot push it
        World targetWorld = new World();

        RagdollBody body;

        int TestPopulation = 20;

        bool isTesting = false;

        public TestScene(Game game) : base(game)
        {
            shader = game.shader;
            this.game = game;

            createScene();
        }

        public override void Update(float dt)
        {
            if (game.KeyboardState.IsKeyPressed(Keys.Escape))
            {
                SceneManager.LoadScene(new BuildScene(game));
                return;
            }

            // Ctrl+N load a creature
            if (game.KeyboardState.IsKeyDown(Keys.LeftControl) &&
                game.KeyboardState.IsKeyPressed(Keys.N))
            {
                if (body != null)
                {
                    MessageBox.Show(
                        "Press Backspace to remove the current creature first.",
                        "Info",
                        MessageBoxButtons.OK
                    );
                }
                else
                {
                    using (var dialog = new OpenFileDialog())
                    {
                        dialog.Title = "Open creature file";
                        dialog.Filter = "Creature File (*.creature)|*.creature";
                        dialog.InitialDirectory = System.IO.Directory.GetCurrentDirectory();

                        if (dialog.ShowDialog() == DialogResult.OK)
                        {
                            try
                            {
                                body = BuilderSaveReadWrite.BuilderLoadFile(
                                    dialog.FileName,
                                    world,
                                    shader,
                                    this
                                );

                                body.initialPos = body.initialConfig.COMPosition;
                                worlds[0].ragdollBody = body;

                                // Use the same self-collision filter as training
                                world.BroadPhaseFilter = new RagdollSelfCollisionFilter(
                                    body.Bones,
                                    body.Joints
                                );



                                foreach (Joint joint in body.Joints)
                                {
                                    joint.Visual.visible = false;
                                }

                                Console.WriteLine("Creature loaded successfully.");
                            }
                            catch (Exception ex)
                            {
                                MessageBox.Show(
                                    $"Failed to load creature: {ex.Message}",
                                    "Error",
                                    MessageBoxButtons.OK
                                );
                            }
                        }
                    }
                }
            }

            // Ctrl+O: load a neural network
            if (game.KeyboardState.IsKeyDown(Keys.LeftControl) &&
                game.KeyboardState.IsKeyPressed(Keys.O))
            {
                if (body == null)
                {
                    MessageBox.Show(
                        "Load a creature first.",
                        "Info",
                        MessageBoxButtons.OK
                    );
                }
                else if (isTesting)
                {
                    MessageBox.Show(
                        "Press Tab to stop the test before loading a network.",
                        "Info",
                        MessageBoxButtons.OK
                    );
                }
                else
                {
                    using (var dialog = new OpenFileDialog())
                    {
                        dialog.Title = "Open NN file";
                        dialog.Filter = "NN File (*.nn)|*.nn";
                        dialog.InitialDirectory = System.IO.Directory.GetCurrentDirectory();

                        if (dialog.ShowDialog() == DialogResult.OK)
                        {
                            try
                            {
                                NeuralNetwork loaded =
                                    NNSaveLoad.LoadNeuralNetwork(dialog.FileName);

                                // SetBrain checks that the network dimensions
                                // match this creature's joint count
                                body.SetBrain(loaded);

                                Console.WriteLine("Neural network loaded successfully.");
                            }
                            catch (Exception ex)
                            {
                                MessageBox.Show(
                                    $"Failed to load neural network: {ex.Message}",
                                    "Error",
                                    MessageBoxButtons.OK
                                );
                            }
                        }
                    }
                }
            }

            // Ctrl+S: save the network
            // Ctrl+Shift+S: save the creature
            if (game.KeyboardState.IsKeyDown(Keys.LeftControl) &&
                game.KeyboardState.IsKeyPressed(Keys.S))
            {
                bool saveCreature =
                    game.KeyboardState.IsKeyDown(Keys.LeftShift) ||
                    game.KeyboardState.IsKeyDown(Keys.RightShift);

                if (body == null)
                {
                    MessageBox.Show(
                        "Load a creature first.",
                        "Info",
                        MessageBoxButtons.OK
                    );
                }
                else if (saveCreature && isTesting)
                {
                    MessageBox.Show(
                        "Press Tab to stop and reset the creature before saving it.",
                        "Info",
                        MessageBoxButtons.OK
                    );
                }
                else if (!saveCreature && body.Brain == null)
                {
                    MessageBox.Show(
                        "Load a neural network first.",
                        "Info",
                        MessageBoxButtons.OK
                    );
                }
                else
                {
                    using (var dialog = new SaveFileDialog())
                    {
                        dialog.Title = saveCreature
                            ? "Save creature file"
                            : "Save NN file";

                        dialog.Filter = saveCreature
                            ? "Creature File (*.creature)|*.creature"
                            : "NN File (*.nn)|*.nn";

                        dialog.DefaultExt = saveCreature ? "creature" : "nn";
                        dialog.AddExtension = true;
                        dialog.InitialDirectory = System.IO.Directory.GetCurrentDirectory();

                        if (dialog.ShowDialog() == DialogResult.OK)
                        {
                            try
                            {
                                if (saveCreature)
                                {
                                    BuilderSaveReadWrite.BuilderSaveFile(
                                        dialog.FileName,
                                        body
                                    );
                                }
                                else
                                {
                                    NNSaveLoad.SaveNeuralNetwork(
                                        body.Brain,
                                        dialog.FileName
                                    );
                                }

                                Console.WriteLine("File saved successfully.");
                            }
                            catch (Exception ex)
                            {
                                MessageBox.Show(
                                    $"Failed to save file: {ex.Message}",
                                    "Error",
                                    MessageBoxButtons.OK
                                );
                            }
                        }
                    }
                }
            }

            // Backspace: remove the creature so another can be loaded
            if (game.KeyboardState.IsKeyPressed(Keys.Backspace) && body != null)
            {
                isTesting = false;

                // Remove constraints before removing their bodies
                foreach (Joint joint in body.Joints)
                {
                    joint.destroy();
                }

                foreach (Bone bone in body.Bones)
                {
                    bone.Visual?.Destroy();
                    world.Remove(bone.RB);
                }

                body = null;
            }

            // Tab: start the test, or stop and reset it
            if (game.KeyboardState.IsKeyPressed(Keys.Tab))
            {
                if (body == null || body.Brain == null)
                {
                    MessageBox.Show(
                        "Load a creature and a neural network first.",
                        "Info",
                        MessageBoxButtons.OK
                    );
                }
                else if (isTesting)
                {
                    isTesting = false;
                    body.reset();
                }
                else
                {
                    body.reset();

                    // Sets the initial target distance used by the network input
                    body.StartTargetPhase(TargetCube.Rbody.Position);

                    for (int i = 0; i < TestPopulation - 1; i++) // '-1' because the first one is foreground
                    {
                        var newWorld = new World();

                        RigidBody floorRB = newWorld.CreateRigidBody();
                        floorRB.AddShape(new BoxShape(new JVector(120, 1f, 120)));
                        floorRB.MotionType = MotionType.Static;
                        floorRB.Position = new JVector(0, -10, 0);

                        RagdollBody newBody = body.Clone(newWorld);
                        NeuralNetwork bgBrain = body.Brain.Copy();
                        newBody.SetBrain(bgBrain);
                        newBody.initialPos = newBody.initialConfig.COMPosition;

                        worlds.Add(new HeadlessSimulationScene(newWorld, newBody));
                    }

                    PhysicsServer.AllowedWorldStep = true;
                    isTesting = true;
                }
            }

            float stepDt = MathF.Min(dt, 1f / 30f);

            // Move the target with the arrow keys
            float targetSpeed = 8f;
            JVector targetPosition = TargetCube.Rbody.Position;

            if (game.KeyboardState.IsKeyDown(Keys.Up))
            {
                targetPosition.Z += targetSpeed * stepDt;
            }

            if (game.KeyboardState.IsKeyDown(Keys.Down))
            {
                targetPosition.Z -= targetSpeed * stepDt;
            }

            if (game.KeyboardState.IsKeyDown(Keys.Left))
            {
                targetPosition.X -= targetSpeed * stepDt;
            }

            if (game.KeyboardState.IsKeyDown(Keys.Right))
            {
                targetPosition.X += targetSpeed * stepDt;
            }

            TargetCube.setPosition(
                targetPosition.X,
                targetPosition.Y,
                targetPosition.Z
            );

            if (isTesting &&
                body != null &&
                PhysicsServer.AllowedWorldStep &&
                stepDt > 0f)
            {
                // Update the network before stepping physics
                body.AdvanceSimulationClock(stepDt);
                body.TargetPosition = TargetCube.Rbody.Position;

                var input = body.GetBrainInputMatrix();
                body.BrainNNFF(input);

                //for (int i = 0; i < 10; i++)
                //    world.Step(stepDt);

                for (int i = 0; i < 10; i++)
                {
                    for (int j = 0; j < worlds.Count; j++)
                        worlds[j].world.Step(stepDt);
                }

            }

            // Update the floor and target visual positions
            foreach (PhysicsObject obj in AllPhysicsObjects)
            {
                obj.Update(dt);
            }
        }

        public override void OnFrameRender(float dt)
        {
            // Update the creature visuals from its physics bodies
            //if (body != null)
            //{
            //    body.Update(dt);
            //}


            if (isTesting)
            {
                worlds[0].ragdollBody.Update(dt);
                for (int j = 0; j < worlds.Count - 1; j++)
                {
                    worlds[j].ragdollBody.Update(dt);
                }
            }

            foreach (var entity in SceneManager.RenderedEntities)
            {
                entity.Draw();
            }
        }

        public override void createScene()
        {
            if (IsReady)
            {
                return;
            }

            base.createScene();

            float[] floorVertex =
                ModelImporter.LoadModel("models/Raw/floor.stl");

            float[] cubeVertex =
                ModelImporter.LoadModel("models/Raw/cube.stl");

            world.AllowDeactivation = false;
            PhysicsServer.AllowedWorldStep = true;

            // Floor
            RigidBody floorRB = world.CreateRigidBody();
            floorRB.AddShape(new BoxShape(new JVector(120, 1f, 120)));
            floorRB.MotionType = MotionType.Static;

            floor = new PhysicsObject(
                "floor",
                shader,
                floorVertex,
                this,
                game,
                floorRB,
                new Vector3(1, 1, 1)
            );

            floor.Scale(6, 0.5f, 6);
            floor.setPosition(new Vector3(0, -10, 0));

            // Target. Its position is changed directly with the arrow keys,
            // so the separate target world does not need to be stepped.
            RigidBody targetRB = targetWorld.CreateRigidBody();
            targetRB.AddShape(new BoxShape(0.5f));
            targetRB.MotionType = MotionType.Kinematic;
            targetRB.AffectedByGravity = false;

            TargetCube = new PhysicsObject("target", shader, cubeVertex, this, game, targetRB, new Vector3(0, 1, 0));

            TargetCube.Scale(0.25f);
            TargetCube.setPosition(5f, -9f, 12f);

            worlds.Add(new HeadlessSimulationScene(world, body));
            

            IsReady = true;

            Console.WriteLine("Test scene controls:");
            Console.WriteLine("Ctrl+N: load creature");
            Console.WriteLine("Ctrl+O: load neural network");
            Console.WriteLine("Ctrl+S: save neural network");
            Console.WriteLine("Ctrl+Shift+S: save creature");
            Console.WriteLine("Tab: start or stop and reset");
            Console.WriteLine("Arrow keys: move target");
            Console.WriteLine("Backspace: remove creature");
            Console.WriteLine("Escape: return to builder");
        }

        public override void destroyScene()
        {
            IsReady = false;

            foreach (var entity in new List<WorldObject>(
                SceneManager.RenderedEntities))
            {
                entity.Destroy();
            }

            worlds.Clear();

            world.Clear();
            world.Dispose();

            targetWorld.Clear();
            targetWorld.Dispose();

            AllPhysicsObjects.Clear();
        }
    }
}