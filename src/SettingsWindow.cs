using System;
using System.Drawing;
using System.Windows.Forms;

namespace Madobe {
    internal sealed partial class SettingsDialog {
        readonly TextBox windowX = new TextBox { Name="WindowX",AccessibleName="X 座標" };
        readonly TextBox windowY = new TextBox { Name="WindowY",AccessibleName="Y 座標" };
        readonly TextBox offsetX = new TextBox { Name="AnchorOffsetX",AccessibleName="X オフセット" };
        readonly TextBox offsetY = new TextBox { Name="AnchorOffsetY",AccessibleName="Y オフセット" };
        readonly TextBox windowWidth = new TextBox { Name="WindowWidth",AccessibleName="幅" };
        readonly TextBox windowHeight = new TextBox { Name="WindowHeight",AccessibleName="高さ" };

        void AddWindowOptions(Rectangle bounds,EditorGrid grid,Size frame) {
            fields.Padding = new Padding(22,0,22,6);
            AddHeading("次回起動時のウィンドウ");
            var position = edited.FixedPosition ?? bounds.Location;
            var coordinates = Coordinates(position,bounds.Location);
            var anchors = AnchorPicker();
            AddWindowMenu("StartupPosition","\uE81D","位置",new[]{"前回の位置","アンカーを指定","座標を指定"},
                (int)edited.Position,index => {
                    edited.Position = (StartupPosition)index;
                    anchors.Visible = edited.Position == StartupPosition.Anchor;
                    coordinates.Visible = edited.Position == StartupPosition.Fixed;
                });
            fields.Controls.Add(anchors);
            fields.Controls.Add(coordinates);
            var area = Screen.FromRectangle(bounds).WorkingArea;
            AddDimension(windowWidth,edited.Width,bounds.Width,area.Width,frame.Width,() => grid.CellSize.Width,
                unit => edited.Width = new WindowDimension(unit,0));
            AddDimension(windowHeight,edited.Height,bounds.Height,area.Height,frame.Height,() => grid.CellSize.Height,
                unit => edited.Height = new WindowDimension(unit,0));
            AddWindowMenu("StartupState","\uE923","表示状態",new[]{"前回の状態","通常","最大化"},
                (int)edited.State,index => edited.State = (StartupState)index);
        }

        void AddWindowMenu(string name,string icon,string label,string[] items,int initial,Action<int> change) {
            var row = new SelectorButton(this,icon) { Name=name,Text=label };
            SetChoices(row,items,initial,change);
            AddRow(row,48);
        }

        void SetChoices(SelectorButton row,string[] items,int initial,Action<int> change) {
            var menu = SelectorMenu(row);
            Action<int> select = index => {
                for (int i=0; i<items.Length; i++) ((ToolStripMenuItem)menu.Items[i]).Checked = i == index;
                row.Value = items[index];
                row.AccessibleName = row.Text+"、"+row.Value;
                row.Invalidate();
                change(index);
            };
            for (int i=0; i<items.Length; i++) {
                int index = i;
                menu.Items.Add(new ToolStripMenuItem(items[i],null,(sender,e) => select(index)));
            }
            select(initial >= 0 && initial < items.Length ? initial : 0);
        }

        void AddDimension(TextBox input,WindowDimension saved,int pixels,int available,int frame,Func<int> cell,Action<SizeUnit> change) {
            bool width = input == windowWidth;
            string label = "通常時の"+input.AccessibleName;
            var panel = new TableLayoutPanel { Anchor=AnchorStyles.Left | AnchorStyles.Right,
                Height=46,Margin=Padding.Empty,Padding=new Padding(12,6,12,6),ColumnCount=4,RowCount=1 };
            panel.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            foreach (int part in new[]{22,32,19,27}) panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,part));
            var units = new SelectorButton(this) { Name=input.Name+"Unit",Text=label,Dock=DockStyle.Fill,Margin=new Padding(3,0,3,0) };
            var current = new ActionButton(this,false) { Name=input.Name+"Current",Text="現在値を使う",
                AccessibleName=label+"の現在値を使う" };
            SetNumber(input,0);
            panel.Controls.Add(new Label { Text=label,AutoSize=true,Anchor=AnchorStyles.Left });
            panel.Controls.Add(units);
            panel.Controls.Add(input);
            panel.Controls.Add(current);
            fields.Controls.Add(panel);

            var items = new[]{"前回の"+input.AccessibleName,"ピクセル（px）",width ? "文字数（列）" : "文字数（行）","画面比率（%）"};
            var values = new string[items.Length];
            int selected = 0;
            if (saved.Unit > SizeUnit.Last && saved.Unit <= SizeUnit.Percent) values[(int)saved.Unit] = saved.Value.ToString();
            Func<string> currentValue = () => {
                switch ((SizeUnit)selected) {
                    case SizeUnit.Cells: return Math.Max(width ? 12 : 3,(pixels-frame)/cell()).ToString();
                    case SizeUnit.Percent: return Math.Max(1,Math.Min(100,(pixels*100+available/2)/available)).ToString();
                    default: return pixels.ToString();
                }
            };
            current.Click += (sender,e) => input.Text = currentValue();
            SetChoices(units,items,(int)saved.Unit,index => {
                values[selected] = input.Text;
                selected = index;
                input.Visible = current.Visible = index != 0;
                input.Text = values[index] ?? currentValue();
                change((SizeUnit)index);
            });
        }

        TableLayoutPanel AnchorPicker() {
            var picker = new TableLayoutPanel { Name="AnchorPicker",AccessibleName="アンカーとオフセット",
                Anchor=AnchorStyles.Left | AnchorStyles.Right,ColumnCount=6,RowCount=3,
                Height=96,Margin=Padding.Empty,Padding=new Padding(14,0,14,3) };
            foreach (int width in new[]{12,12,12,29,25,10}) picker.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,width));
            for (int i=0; i<3; i++) picker.RowStyles.Add(new RowStyle(SizeType.Percent,1));

            var title = new Label { AutoSize=true,Anchor=AnchorStyles.Left,Margin=new Padding(20,0,0,0) };
            picker.Controls.Add(title,3,0);
            picker.SetColumnSpan(title,3);
            var horizontal = new Label { AutoSize=true,Anchor=AnchorStyles.Right };
            var vertical = new Label { AutoSize=true,Anchor=AnchorStyles.Right };
            picker.Controls.Add(horizontal,3,1);
            picker.Controls.Add(vertical,3,2);
            SetNumber(offsetX,edited.AnchorOffset.X);
            SetNumber(offsetY,edited.AnchorOffset.Y);
            picker.Controls.Add(offsetX,4,1);
            picker.Controls.Add(offsetY,4,2);
            for (int row=1; row<=2; row++)
                picker.Controls.Add(new Label { Text="px",AutoSize=true,Anchor=AnchorStyles.Left },5,row);

            string[] names = {"左上","上中央","右上","左中央","中央","右中央","左下","下中央","右下"};
            const string arrows = "↖↑↗←●→↙↓↘";
            for (int i=0; i<names.Length; i++) {
                int index = i;
                var button = new AnchorButton(this) { Name="Anchor"+(WindowAnchor)i,AccessibleName=names[i],
                    Text=arrows[i].ToString(),TabIndex=i };
                picker.Controls.Add(button,i%3,i/3);
                button.CheckedChanged += (sender,e) => {
                    if (!button.Checked) return;
                    edited.Anchor = (WindowAnchor)index;
                    title.Text = names[index]+"からのオフセット";
                    horizontal.Text = index%3 == 2 ? "X（左へ）" : "X（右へ）";
                    vertical.Text = index/3 == 2 ? "Y（上へ）" : "Y（下へ）";
                };
                button.Checked = edited.Anchor == (WindowAnchor)i;
            }
            offsetX.TabIndex = 9;
            offsetY.TabIndex = 10;
            return picker;
        }

        static void SetNumber(TextBox input,int value) {
            input.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            input.TextAlign = HorizontalAlignment.Right;
            input.BorderStyle = BorderStyle.FixedSingle;
            input.Margin = new Padding(3,0,3,0);
            input.Text = value.ToString();
        }

        TableLayoutPanel Coordinates(Point position,Point bounds) {
            var pair = new TableLayoutPanel { Anchor=AnchorStyles.Left | AnchorStyles.Right,ColumnCount=6,RowCount=1,
                Height=44,Margin=Padding.Empty,Padding=new Padding(8,5,8,5) };
            pair.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            foreach (int width in new[]{10,20,12,20,9,29}) pair.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,width));
            SetNumber(windowX,position.X);
            SetNumber(windowY,position.Y);
            var current = new ActionButton(this,false) { Text="現在値を使う",Name="WindowXCurrent",
                AccessibleName="通常時のXとYを使う" };
            current.Click += (sender,e) => {
                windowX.Text = bounds.X.ToString();
                windowY.Text = bounds.Y.ToString();
            };
            pair.Controls.Add(new Label { Text="X",AutoSize=true,Anchor=AnchorStyles.Right });
            pair.Controls.Add(windowX);
            pair.Controls.Add(new Label { Text="Y",AutoSize=true,Anchor=AnchorStyles.Right });
            pair.Controls.Add(windowY);
            pair.Controls.Add(new Label { Text="px",AutoSize=true,Anchor=AnchorStyles.Left });
            pair.Controls.Add(current);
            return pair;
        }

        bool ReadWindowOptions(Preferences snapshot) {
            int x,y;
            if (snapshot.Position == StartupPosition.Fixed) {
                if (!ReadNumber(windowX,Int32.MinValue,out x) || !ReadNumber(windowY,Int32.MinValue,out y)) return false;
                snapshot.FixedPosition = new Point(x,y);
            } else if (snapshot.Position == StartupPosition.Anchor) {
                if (!ReadNumber(offsetX,Int32.MinValue,out x) || !ReadNumber(offsetY,Int32.MinValue,out y)) return false;
                snapshot.AnchorOffset = new Point(x,y);
            }
            return ReadDimension(windowWidth,ref snapshot.Width) && ReadDimension(windowHeight,ref snapshot.Height);
        }

        bool ReadDimension(TextBox input,ref WindowDimension dimension) {
            bool width = input == windowWidth;
            switch (dimension.Unit) {
                case SizeUnit.Pixels: return ReadNumber(input,width ? Owner.MinimumSize.Width : Owner.MinimumSize.Height,out dimension.Value);
                case SizeUnit.Cells: return ReadNumber(input,width ? 12 : 3,out dimension.Value);
                case SizeUnit.Percent: return ReadNumber(input,1,out dimension.Value,100);
                default: return true;
            }
        }

        bool ReadNumber(TextBox input,int minimum,out int value,int maximum=Int32.MaxValue) {
            if (Int32.TryParse(input.Text,out value) && value >= minimum && value <= maximum) return true;
            ((SettingsTab)tabs.Controls["WindowTab"]).PerformClick();
            input.Focus();
            input.SelectAll();
            string range = maximum != Int32.MaxValue ? minimum+"～"+maximum+" の" : minimum > 0 ? minimum+" 以上の" : "";
            MessageBox.Show(this,input.AccessibleName+"には"+range+"整数を入力してください。","Madobe",
                MessageBoxButtons.OK,MessageBoxIcon.Warning);
            return false;
        }
    }
}
