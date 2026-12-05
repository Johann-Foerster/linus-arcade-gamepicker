using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Xml.Serialization;
using HIDMaestro;

namespace Arcade {
    class Checks {
        static void Check(bool ok,string message) { if(!ok) throw new Exception(message); }
        static void CheckGameExit(string command) {
            var start = new ProcessStartInfo(command, "/d /c set /p exitCheck=") {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true
            };
            using (var game = Process.Start(start)) {
                try {
                    var gameExit = new GameExit();
                    gameExit.Update(game, true, 0);
                    gameExit.Update(game, true, 1.9);
                    Check(!game.HasExited, "Game exited before two seconds");
                    gameExit.Update(game, false, 1.95);
                    gameExit.Update(game, true, 2);
                    gameExit.Update(game, true, 3.9);
                    Check(!game.HasExited, "Releasing a button did not reset the hold");
                    gameExit.Update(game, true, 4);
                    Check(game.WaitForExit(5000), "Controller exit did not terminate the windowless game");
                } finally {
                    game.StandardInput.Close();
                }
            }
        }
        static void CheckPelletRespawns() {
            var maze=new Maze();
            maze.Ghosts=new Runner[0];
            var first=new Point(11,6);
            var second=new Point(11,5);
            maze.Tick(.2,1,0);
            Check(maze.LastCue==MazeCue.Pellet && !maze.Pellets.Contains(first),"First pellet was not collected");
            maze.Tick(.2,0,1);
            Check(!maze.Pellets.Contains(second),"Second pellet was not collected");
            maze.Tick(0,0,9.99);
            Check(maze.LastCue==MazeCue.None && !maze.Pellets.Contains(first),"First pellet respawned early");
            maze.Tick(0,0,10);
            Check(maze.Pellets.Contains(first) && !maze.Pellets.Contains(second),"Pellets did not respawn independently");
            maze.Tick(0,0,11);
            Check(maze.Pellets.Contains(second) && maze.LastCue==MazeCue.None,"Second pellet did not stay visible under the player");

            var clearMaze=new Maze();
            clearMaze.Pellets.Clear();
            clearMaze.Pellets.Add(first);
            clearMaze.Tick(.2,1,0);
            Check(clearMaze.LastCue==MazeCue.Cleared && clearMaze.Pellets.Count==0,"Clearing the maze refilled pellets early or lost the clear cue");
            clearMaze.Respawn();
            clearMaze.Tick(0,0,10);
            Check(clearMaze.Pellets.Contains(first),"Pellet did not respawn while the player was idle");
        }
        static void CheckTurnTolerance() {
            var junction=new Point(5,13);
            var north=new Point(5,12);
            var maze=new Maze();
            maze.Ghosts=new Runner[0];
            maze.Player=new Runner(new Point(6,13));
            maze.Tick(.8/5.25,4,0);
            maze.Tick(.4/5.25,1,1);
            Check(maze.Player.Cell==junction && maze.Player.Next==north,"Early turn was not buffered");

            maze.Player=new Runner(new Point(6,13));
            maze.Tick(1.25/5.25,4,2);
            maze.Tick(.1/5.25,1,3);
            Check(maze.Player.Cell==junction && maze.Player.Next==north,"Late turn missed a nearby opening");

            maze.Player=new Runner(new Point(6,13));
            maze.Tick(1.4/5.25,4,4);
            maze.Tick(.1/5.25,1,5);
            Check(maze.Player.Cell==junction && maze.Player.Next==new Point(4,13),"Turn returned to an opening outside the tolerance");

            maze.Player=new Runner(new Point(6,13));
            maze.Tick(.15/5.25,4,6);
            maze.Tick(.1/5.25,1,7);
            Check(maze.Player.Next==junction && maze.Player.Progress>.2,"A wall interrupted forward movement");
        }
        static void CheckPadMapping() {
            using var context = new HMContext();
            context.LoadDefaultProfiles();
            var profile = context.GetProfile("xbox-360-wired");
            Check(profile != null, "HIDMaestro Xbox 360 profile missing");
            var neutral = new PadReport().ToState(profile);
            Check(neutral.Buttons == HMButton.None && neutral.Hat == HMHat.None &&
                  neutral.Axes[profile.Sticks[0].YAxis] == .5f, "Virtual controller did not start neutral");
            var diagonal = new PadReport { Buttons=0x1009, LY=short.MaxValue, RX=short.MinValue, LT=255 }.ToState(profile);
            Check(diagonal.Buttons==HMButton.A && diagonal.Hat==HMHat.NorthEast &&
                  diagonal.Axes[profile.Sticks[0].YAxis]==0 && diagonal.Axes[profile.Sticks[1].XAxis]==0 &&
                  diagonal.Axes[profile.Triggers[0].Axis]==1, "HIDMaestro report mapping failed");
            var bindings = new[] {
                new PadBinding { Device=0, Input=37, Target=PadTarget.LeftRight },
                new PadBinding { Device=0, Input=39, Target=PadTarget.LeftLeft },
                new PadBinding { Device=1, Input=32, Target=PadTarget.RightUp },
                new PadBinding { Device=1, Input=31, Target=PadTarget.A },
                new PadBinding { Device=0, Input=4, Target=PadTarget.RT },
                new PadBinding { Device=0, Input=1, Target=PadTarget.A, Slot=1 }
            };
            var states = new[] { (1UL << 37) | 16, (1UL << 32) | (1UL << 31) };
            var report = PadReport.Compose(bindings, states);
            Check(report.LX==32767 && report.RY==32767 && report.Buttons==0x1000 && report.RT==255, "Simultaneous Xbox mapping failed");
            states[0] |= 1UL << 39;
            states[1] = 0;
            report = PadReport.Compose(bindings, states);
            Check(report.LX==0 && report.RY==0 && report.Buttons==0, "Release or opposite directions failed");
            states[0] = 2;
            states[1] = 1UL << 31;
            Check(PadReport.Compose(bindings, states).Buttons==0x1000, "Overlapping A inputs failed");
            states[1] = 0;
            Check(PadReport.Compose(bindings, states).Buttons==0x1000, "Releasing one A input released both");
            states[0] = 0;
            Check(PadReport.Compose(bindings, states).Buttons==0, "Releasing both A inputs left A held");
            using (var editor = new PadEditor(bindings)) Check(editor.Bindings.Length==bindings.Length, "Mapping editor lost assignments");
            var serializer = new System.Xml.Serialization.XmlSerializer(typeof(Exit));
            using (var stream = new MemoryStream()) {
                serializer.Serialize(stream, new Exit { CombineControllers=true, PadBindings=bindings });
                stream.Position=0;
                var restored=(Exit)serializer.Deserialize(stream);
                Check(restored.CombineControllers && restored.PadBindings[3].Input==31, "Xbox profile persistence failed");
                using (var editor = new PadEditor(restored.PadBindings)) {
                    var pair = Array.FindAll(editor.Bindings, b=>b.Target==PadTarget.A);
                    Check(pair.Length==2 && pair[0].Device==1 && pair[0].Slot==0 && pair[1].Device==0 && pair[1].Slot==1,
                          "Editor lost an alternative input after reloading");
                }
            }
            using (var reader = new StringReader("<Exit><Title>Legacy</Title></Exit>"))
                Check(!((Exit)serializer.Deserialize(reader)).CombineControllers, "Legacy profile enabled Xbox emulation");
        }
        static void CheckShutdownHotkey() {
            var hotkey = new ShutdownHotkey();
            Check(!hotkey.Update(false, true, 0), "Shutdown triggered on initial press");
            Check(!hotkey.Update(false, true, 2.9), "Shutdown triggered before three seconds");
            Check(!hotkey.Update(false, false, 2.95), "Shutdown triggered on release");
            Check(!hotkey.Update(false, true, 3), "Shutdown hold did not reset on release");
            Check(hotkey.Update(false, true, 6), "Shutdown did not trigger after three seconds");
            Check(!hotkey.Update(false, true, 7), "Shutdown triggered twice during one hold");
            hotkey.Update(false, false, 8);

            hotkey.Update(true, true, 9);
            Check(!hotkey.Update(true, true, 12), "Shutdown triggered while a game was open");
            Check(!hotkey.Update(false, true, 13), "Shutdown triggered on return to the picker");
            Check(!hotkey.Update(false, true, 16), "A hold carried over from the game");
            hotkey.Update(false, false, 17);
            hotkey.Update(false, true, 18);
            Check(hotkey.Update(false, true, 21), "Shutdown did not trigger after a fresh hold");
        }
        [DllImport("xinput1_4.dll")]
        static extern uint XInputGetState(uint index, byte[] state);
        static int XInputSlots() {
            int slots=0;
            var state=new byte[16];
            for (uint index=0; index<4; index++)
                if (XInputGetState(index,state)==0) slots |= 1 << (int)index;
            return slots;
        }
        static void CheckControllerService(string gameTitle) {
            using var user=System.Security.Principal.WindowsIdentity.GetCurrent();
            Check(!new System.Security.Principal.WindowsPrincipal(user).IsInRole(
                System.Security.Principal.WindowsBuiltInRole.Administrator),"Run this test without elevation.");
            var game=Array.Find(Library.Read().Exits,e=>e.CombineControllers &&
                String.Equals(e.Title,gameTitle,StringComparison.OrdinalIgnoreCase));
            Check(game!=null,"No mapped game with this title.");
            int before=XInputSlots();
            for (int attempt=1; attempt<=2; attempt++) {
                using (var session=new XboxSession(game.PadBindings)) {
                    Check(System.Threading.SpinWait.SpinUntil(()=>{
                        session.Update();
                        return (XInputSlots() & ~before)!=0;
                    },10000),"No new XInput controller appeared.");
                    Console.WriteLine("Session "+attempt+": virtual Xbox controller connected for "+game.Title);
                }
                Check(System.Threading.SpinWait.SpinUntil(()=>XInputSlots()==before,10000),
                    "The virtual controller did not disconnect.");
            }
        }
        [STAThread] public static void Main(string[] args) {
            if (args.Length==2 && args[0]=="--check-controller-service") {
                CheckControllerService(args[1]);
                return;
            }
            var maze=new Maze();
            var seen=new HashSet<Point>(); var queue=new Queue<Point>(); queue.Enqueue(maze.Player.Cell);
            while(queue.Count>0) {
                Point p=queue.Dequeue(); if(!Maze.Open(p.X,p.Y) || !seen.Add(p)) continue;
                foreach(var delta in new[]{new Size(1,0),new Size(-1,0),new Size(0,1),new Size(0,-1)}) queue.Enqueue(Point.Add(p,delta));
            }
            foreach(var p in Maze.Gates) Check(seen.Contains(p),"Unreachable exit");
            foreach(var p in maze.Pellets) Check(seen.Contains(p),"Unreachable pellet");
            var ghostSpawns=new HashSet<Point>();
            Check(maze.Ghosts.Length==5,"Expected five ghosts");
            foreach(var ghost in maze.Ghosts)
                Check(seen.Contains(ghost.Cell) && ghostSpawns.Add(ghost.Cell),"Invalid or duplicate ghost spawn");
            CheckPelletRespawns();
            CheckTurnTolerance();
            CheckShutdownHotkey();
            CheckPadMapping();
            for(int i=0;i<4;i++) {
                var gate=Maze.Gates[i];
                maze.Respawn(); maze.Player=new Runner(new Point(i%2==0?1:21,gate.Y));
                int result=-1;
                for(int n=0;n<40 && result<0;n++) result=maze.Tick(.016,i%2==0?4:2,i+n*.016);
                Check(result==i,"Wrong gate trigger");
            }
            for(int life=0;life<10;life++) {
                maze.Respawn();
                maze.Ghosts[life%maze.Ghosts.Length]=new Runner(maze.Player.Cell);
                maze.Tick(.016,1,4+life*.016); Check(maze.Player.Cell==new Point(11,7) && maze.Player.Progress==0,"Respawn failed");
                Check(maze.LastCue==MazeCue.Caught,"Missing ghost collision cue");
            }
            string dir=Path.Combine(Path.GetTempPath(),"Arcade checks "+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string shortcut=Path.Combine(dir,"test game.lnk");
            try {
                string command=Path.Combine(Environment.SystemDirectory,"cmd.exe");
                CheckGameExit(command);
                var direct=new Exit { Target=command, Arguments="/d /c exit 7", Folder=dir };
                using(var proc=Library.Start(direct)) { Check(proc.WaitForExit(5000) && proc.ExitCode==7,"Direct launch failed"); }
                dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                dynamic link=shell.CreateShortcut(shortcut);
                link.TargetPath=command; link.Arguments="/d /c exit"; link.WorkingDirectory=dir; link.Save();
                Marshal.FinalReleaseComObject(link); Marshal.FinalReleaseComObject(shell);
                using(var proc=Library.Start(new Exit { Target=shortcut,Arguments="13" })) { Check(proc.WaitForExit(5000) && proc.ExitCode==13,"Shortcut arguments failed"); }
                using(var picker=new Picker()) using(var bitmap=new Bitmap(1920,1080)) using(var g=Graphics.FromImage(bitmap)) {
                    picker.PaintScene(g,bitmap.Size);
                    if(Environment.GetEnvironmentVariable("ARCADE_PREVIEW")!=null) bitmap.Save(Environment.GetEnvironmentVariable("ARCADE_PREVIEW"),System.Drawing.Imaging.ImageFormat.Png);
                }
                using(var setup=new Setup(new Library())) { setup.PerformLayout(); }
                Native.Stick();
                Console.WriteLine("Passed maze connectivity, four exit triggers, player and pellet respawns, executable and shortcut launches, controller exit and shutdown timing, rendering, setup construction, Xbox mapping and input polling.");
            } finally { File.Delete(shortcut); Directory.Delete(dir); }
        }
    }
}
