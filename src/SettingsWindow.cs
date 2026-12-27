using System;
using System.Drawing;
using System.Windows.Forms;

namespace Madobe {
    internal sealed partial class SettingsDialog {
        readonly TextBox windowX = new TextBox { Name="WindowX",AccessibleName="X 座標" };
        readonly TextBox windowY = new TextBox { Name="WindowY",AccessibleName="Y 座標" };
        readonly TextBox windowWidth = new TextBox { Name="WindowWidth",AccessibleName="幅" };
        readonly TextBox windowHeight = new TextBox { Name="WindowHeight",AccessibleName="高さ" };

        void AddWindowOptions(Rectangle bounds) {
            AddHeading("次回起動時のウィンドウ");
            var position = edited.FixedPosition ?? bounds.Location;
            var size = edited.FixedSize ?? bounds.Size;
            var coordinates = NumberPair("X",windowX,position.X,"Y",windowY,position.Y,bounds.X,bounds.Y);
            var dimensions = NumberPair("幅",windowWidth,size.Width,"高さ",windowHeight,size.Height,bounds.Width,bounds.Height);
            AddWindowMenu("StartupPosition","\uE81D","位置",new[]{"前回の位置","画面中央","座標を指定"},
                (int)edited.Position,index => {
                    edited.Position = (StartupPosition)index;
                    coordinates.Visible = edited.Position == StartupPosition.Fixed;
                });
            fields.Controls.Add(coordinates);
            AddWindowMenu("StartupSize","\uE740","通常時のサイズ",new[]{"前回のサイズ","既定のサイズ","サイズを指定"},
                (int)edited.SizeMode,index => {
                    edited.SizeMode = (StartupSize)index;
                    dimensions.Visible = edited.SizeMode == StartupSize.Fixed;
                });
            fields.Controls.Add(dimensions);
            AddWindowMenu("StartupState","\uE923","表示状態",new[]{"前回の状態","通常","最大化"},
                (int)edited.State,index => edited.State = (StartupState)index);
        }

        void AddWindowMenu(string name,string icon,string label,string[] items,int initial,Action<int> change) {
            var row = new SelectorButton(this,icon) { Name=name,Text=label };
            var menu = SelectorMenu(row);
            Action<int> select = index => {
                for (int i=0; i<items.Length; i++) ((ToolStripMenuItem)menu.Items[i]).Checked = i == index;
                row.Value = items[index];
                row.AccessibleName = label+"、"+row.Value;
                row.Invalidate();
                change(index);
            };
            for (int i=0; i<items.Length; i++) {
                int index = i;
                menu.Items.Add(new ToolStripMenuItem(items[i],null,(sender,e) => select(index)));
            }
            select(initial >= 0 && initial < items.Length ? initial : 0);
            AddRow(row);
        }

        TableLayoutPanel NumberPair(string first,TextBox a,int valueA,string second,TextBox b,int valueB,int currentA,int currentB) {
            var pair = new TableLayoutPanel { Anchor=AnchorStyles.Left | AnchorStyles.Right,ColumnCount=6,
                Height=44,Margin=Padding.Empty,Padding=new Padding(8,5,8,5) };
            foreach (int width in new[]{10,20,12,20,9,29}) pair.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,width));
            foreach (var input in new[]{a,b}) {
                input.Anchor = AnchorStyles.Left | AnchorStyles.Right;
                input.TextAlign = HorizontalAlignment.Right;
                input.BorderStyle = BorderStyle.FixedSingle;
            }
            a.Text = valueA.ToString();
            b.Text = valueB.ToString();
            var current = new ActionButton(this,false) { Text="現在値を使う",Name=a.Name+"Current",
                AccessibleName="通常時の"+first+"と"+second+"を使う" };
            current.Click += (sender,e) => {
                a.Text = currentA.ToString();
                b.Text = currentB.ToString();
            };
            pair.Controls.Add(new Label { Text=first,AutoSize=true,Anchor=AnchorStyles.Right });
            pair.Controls.Add(a);
            pair.Controls.Add(new Label { Text=second,AutoSize=true,Anchor=AnchorStyles.Right });
            pair.Controls.Add(b);
            pair.Controls.Add(new Label { Text="px",AutoSize=true,Anchor=AnchorStyles.Left });
            pair.Controls.Add(current);
            return pair;
        }

        bool ReadWindowOptions(Preferences snapshot) {
            int x,y,w,h;
            if (snapshot.Position == StartupPosition.Fixed) {
                if (!ReadNumber(windowX,Int32.MinValue,out x) || !ReadNumber(windowY,Int32.MinValue,out y)) return false;
                snapshot.FixedPosition = new Point(x,y);
            }
            if (snapshot.SizeMode == StartupSize.Fixed) {
                if (!ReadNumber(windowWidth,Owner.MinimumSize.Width,out w) ||
                    !ReadNumber(windowHeight,Owner.MinimumSize.Height,out h)) return false;
                snapshot.FixedSize = new Size(w,h);
            }
            return true;
        }

        bool ReadNumber(TextBox input,int minimum,out int value) {
            if (Int32.TryParse(input.Text,out value) && value >= minimum) return true;
            ((SettingsTab)tabs.Controls["WindowTab"]).PerformClick();
            input.Focus();
            input.SelectAll();
            string range = minimum > 0 ? minimum+" 以上の" : "";
            MessageBox.Show(this,input.AccessibleName+"には"+range+"整数を入力してください。","Madobe",
                MessageBoxButtons.OK,MessageBoxIcon.Warning);
            return false;
        }
    }
}
