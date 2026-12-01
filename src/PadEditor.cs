using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace Arcade {
    sealed class PadEditor : Form {
        sealed class Diagram : Panel {
            public Diagram() { DoubleBuffered = true; }
            protected override void OnPaintBackground(PaintEventArgs e) {
                base.OnPaintBackground(e);
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var path = new GraphicsPath()) {
                    path.AddBezier(70,120, 80,49, 155,45, 205,66);
                    path.AddBezier(205,66, 260,80, 399,80, 455,66);
                    path.AddBezier(455,66, 520,40, 578,55, 601,125);
                    path.AddBezier(601,125, 628,220, 677,370, 604,347);
                    path.AddBezier(604,347, 565,334, 537,253, 493,251);
                    path.AddBezier(493,251, 420,289, 253,289, 182,251);
                    path.AddBezier(182,251, 138,255, 104,346, 65,350);
                    path.AddBezier(65,350, 9,350, 47,205, 70,120);
                    path.CloseFigure();
                    using (var fill = new SolidBrush(Color.FromArgb(48,55,63))) e.Graphics.FillPath(fill,path);
                }
            }
        }
        readonly Diagram diagram = new Diagram { Size = new Size(675,365), Location = new Point(9,8) };
        readonly Dictionary<PadTarget,Button> controls = new Dictionary<PadTarget,Button>();
        readonly Dictionary<PadTarget,PadBinding>[] slots = {
            new Dictionary<PadTarget,PadBinding>(), new Dictionary<PadTarget,PadBinding>()
        };
        readonly RadioButton second = new RadioButton { Text="Input 2", AutoSize=true };
        int Slot { get { return second.Checked ? 1 : 0; } }
        readonly ToolTip tips = new ToolTip();
        readonly Timer poll = new Timer { Interval = 25 };
        readonly ulong[] previous = new ulong[Native.JoystickSlots];
        readonly Label status = new Label { Location = new Point(20,377), Size = new Size(660,50) };
        readonly Button clear = new Button { Text = "Clear selected", AutoSize = true, Enabled = false };
        PadTarget? selected;
        bool learning;
        public PadBinding[] Bindings { get { return slots.SelectMany(s=>s.Values).OrderBy(b=>b.Target).ToArray(); } }

        public PadEditor(PadBinding[] saved) {
            Text = "Xbox controller mapping";
            AutoScaleMode = AutoScaleMode.None;
            Font = SystemFonts.MessageBoxFont;
            ClientSize = new Size(695,478);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            Controls.Add(diagram); Controls.Add(status);
            if (saved != null) foreach (var b in saved)
                if (b != null && b.Valid && b.Slot >= 0 && b.Slot < slots.Length) slots[b.Slot][b.Target] = b;
            Add(PadTarget.LT,"LT",118,9); Add(PadTarget.RT,"RT",509,9);
            Add(PadTarget.LB,"LB",118,40); Add(PadTarget.RB,"RB",509,40);
            Cross("Left stick",157,136,PadTarget.LeftUp,PadTarget.LS);
            Cross("D-pad",268,220,PadTarget.Up,null);
            Cross("Right stick",418,220,PadTarget.RightUp,PadTarget.RS);
            Add(PadTarget.Back,"Back",273,102); Add(PadTarget.Start,"Start",351,102);
            Add(PadTarget.Y,"Y",505,76); Add(PadTarget.X,"X",460,108);
            Add(PadTarget.B,"B",550,108); Add(PadTarget.A,"A",505,140);
            var actions = new FlowLayoutPanel { Location=new Point(16,429), Size=new Size(665,42) };
            var ok = new Button { Text="Apply mapping", AutoSize=true, DialogResult=DialogResult.OK };
            var cancel = new Button { Text="Cancel", AutoSize=true, DialogResult=DialogResult.Cancel };
            var first = new RadioButton { Text="Input 1", AutoSize=true, Checked=true };
            second.CheckedChanged += delegate { if (selected.HasValue) BeginLearning(); };
            actions.Controls.Add(first); actions.Controls.Add(second);
            clear.Click += delegate {
                slots[Slot].Remove(selected.Value);
                learning = false; ShowAssignment(); RefreshTips();
            };
            actions.Controls.Add(clear); actions.Controls.Add(ok); actions.Controls.Add(cancel);
            Controls.Add(actions); CancelButton = cancel;
            status.Text = "Select an Xbox control, then press a button or move an arcade stick.";
            RefreshTips();
            poll.Tick += delegate { Poll(); };
            Shown += delegate { poll.Start(); };
            Disposed += delegate { poll.Dispose(); tips.Dispose(); };
        }
        void Cross(string label, int x, int y, PadTarget first, PadTarget? click) {
            Add(first,"▲",x-22,y-45);
            Add(first+1,"▶",x+23,y-13);
            Add(first+2,"▼",x-22,y+19);
            Add(first+3,"◀",x-67,y-13);
            if (click.HasValue) Add(click.Value,click.Value.ToString(),x-22,y-13);
            diagram.Controls.Add(new Label { Text=label, Location=new Point(x-45,y+49), Size=new Size(90,20),
                BackColor=Color.FromArgb(48,55,63), ForeColor=Color.White, TextAlign=ContentAlignment.MiddleCenter });
        }
        void Add(PadTarget t,string label,int x,int y) {
            var button = new Button { Text=label, Location=new Point(x,y), Size=new Size(45,28), FlatStyle=FlatStyle.Flat };
            button.AccessibleName = t.ToString();
            button.Click += delegate {
                selected = t;
                BeginLearning();
            };
            controls.Add(t,button); diagram.Controls.Add(button);
        }
        void BeginLearning() {
            learning = true;
            for (int i=0;i<previous.Length;i++) Native.ReadPad(i,out previous[i]);
            ShowAssignment();
        }
        string Describe(PadTarget target, int slot) {
            PadBinding b;
            return "Input " + (slot+1) + ": " + (slots[slot].TryGetValue(target,out b) ? b.Description : "Unassigned");
        }
        void ShowAssignment() {
            status.Text = selected + "   ·   " + Describe(selected.Value,0) + "   ·   " + Describe(selected.Value,1)
                + (learning ? "\nPress a button or move a stick for Input " + (Slot+1) + "." : "");
            clear.Enabled = slots[Slot].ContainsKey(selected.Value);
        }
        void RefreshTips() {
            foreach (var item in controls) {
                tips.SetToolTip(item.Value,item.Key + "\n" + Describe(item.Key,0) + "\n" + Describe(item.Key,1));
            }
        }
        void Poll() {
            var states = new ulong[previous.Length];
            for (int i=0;i<states.Length;i++) {
                Native.ReadPad(i,out states[i]);
                ulong pressed = states[i] & ~previous[i];
                previous[i] = states[i];
                if (!learning || pressed == 0) continue;
                int input = 0;
                while ((pressed & (1UL << input)) == 0) input++;
                PadBinding other;
                if (slots[1-Slot].TryGetValue(selected.Value,out other) && other.Device == i && other.Input == input) {
                    status.Text = "Already assigned to Input " + (other.Slot+1) + ". Press a different input.";
                    continue;
                }
                slots[Slot][selected.Value] = new PadBinding { Target=selected.Value, Device=i, Input=input, Slot=Slot };
                learning = false; ShowAssignment(); RefreshTips();
            }
            foreach (var item in controls) {
                bool bound = false, down = false;
                foreach (var slot in slots) {
                    PadBinding b;
                    if (!slot.TryGetValue(item.Key,out b)) continue;
                    bound = true;
                    down |= (states[b.Device] & (1UL << b.Input)) != 0;
                }
                Color color = learning && selected == item.Key ? Color.Gold : down ? Color.SpringGreen :
                    bound ? Color.LightBlue : Color.WhiteSmoke;
                if (item.Value.BackColor != color) item.Value.BackColor = color;
            }
        }
    }
}
