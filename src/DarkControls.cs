// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Lifium
{
    internal class DarkButton : Button
    {
        private bool hover;
        internal bool Primary;
        internal bool Selected;
        internal bool Card;
        internal string CardNumber;
        internal string CardTitle;
        internal string CardNote;
        internal DarkButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            FlatStyle=FlatStyle.Flat; FlatAppearance.BorderSize=0; Cursor=Cursors.Hand;
            UseVisualStyleBackColor=false;
        }
        protected override void OnMouseEnter(EventArgs e) { hover=true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover=false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            e.Graphics.Clear(Parent == null ? Color.FromArgb(18,18,20) : Parent.BackColor);
            var rect=new Rectangle(1,1,Width-3,Height-3);
            using (var shape=Round(rect, Card ? 12 : 8))
            using (var fill=new SolidBrush(Color.FromArgb(!Enabled ? 23 : hover ? 47 : Primary || Selected ? 43 : Card ? 30 : 28, !Enabled ? 23 : hover ? 47 : Primary || Selected ? 43 : Card ? 30 : 28, !Enabled ? 25 : hover ? 51 : Primary || Selected ? 48 : Card ? 34 : 32)))
            using (var border=new Pen(Color.FromArgb(hover || Selected ? 87 : 53, hover || Selected ? 87 : 53, hover || Selected ? 94 : 59)))
            { e.Graphics.FillPath(fill,shape); e.Graphics.DrawPath(border,shape); }
            Color ink=Enabled ? Color.FromArgb(235,235,238) : Color.FromArgb(102,102,110);
            if (Card)
            {
                float scale=e.Graphics.DpiX/96f;
                using(var small=new Font("Segoe UI",9))
                using(var title=new Font("Segoe UI",12,FontStyle.Bold))
                {
                    int inset=(int)(22*scale);
                    TextRenderer.DrawText(e.Graphics,CardNumber,small,new Rectangle(inset,(int)(20*scale),Width-inset*2,(int)(24*scale)),Color.FromArgb(125,125,135),TextFormatFlags.Left);
                    TextRenderer.DrawText(e.Graphics,CardTitle,title,new Rectangle(inset,(int)(66*scale),Width-inset*2,(int)(34*scale)),ink,TextFormatFlags.Left|TextFormatFlags.EndEllipsis);
                    TextRenderer.DrawText(e.Graphics,CardNote,small,new Rectangle(inset,(int)(110*scale),Width-inset*2,(int)(40*scale)),Color.FromArgb(150,150,160),TextFormatFlags.Left|TextFormatFlags.WordBreak);
                }
            }
            else TextRenderer.DrawText(e.Graphics,Text,Font,Rectangle.Inflate(ClientRectangle,-12,-4),ink,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(e.Graphics,Rectangle.Inflate(ClientRectangle,-5,-5),ink,Color.FromArgb(28,28,32));
        }
        private static GraphicsPath Round(Rectangle r,int radius)
        {
            var p=new GraphicsPath(); int d=radius*2;
            p.AddArc(r.Left,r.Top,d,d,180,90); p.AddArc(r.Right-d,r.Top,d,d,270,90);
            p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90); p.AddArc(r.Left,r.Bottom-d,d,d,90,90); p.CloseFigure(); return p;
        }
    }

    // Panels replace native Windows tabs so no light tab chrome is painted.
    internal sealed class PageHost : Panel
    {
        internal readonly List<Panel> TabPages=new List<Panel>();
        private readonly List<DarkButton> navigation=new List<DarkButton>();
        private int index;
        internal event EventHandler SelectedIndexChanged;
        internal int SelectedIndex
        {
            get { return index; }
            set { if(value<0 || value>=TabPages.Count || value==index) return; index=value; UpdatePages(); if(SelectedIndexChanged!=null) SelectedIndexChanged(this,EventArgs.Empty); }
        }
        internal Panel SelectedTab { get { return TabPages[index]; } set { SelectedIndex=TabPages.IndexOf(value); } }
        internal void Initialize()
        {
            BackColor=Color.FromArgb(18,18,20);
            for(int i=0;i<TabPages.Count;i++)
            {
                int target=i;
                var button=new DarkButton { Text=TabPages[i].Text, Font=new Font("Segoe UI",10) };
                button.SetBounds(i*156,0,144,38); button.Click+=delegate { SelectedIndex=target; };
                navigation.Add(button); Controls.Add(button);
                var page=TabPages[i]; page.SetBounds(0,58,Width,Height-58); page.BackColor=Color.FromArgb(24,24,27); Controls.Add(page);
            }
            UpdatePages();
        }
        private void UpdatePages()
        {
            for(int i=0;i<TabPages.Count;i++) { TabPages[i].Visible=i==index; if(i<navigation.Count) { navigation[i].Selected=i==index; navigation[i].Invalidate(); } }
        }
    }
}
