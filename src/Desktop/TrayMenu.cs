using System;
using System.Drawing;
using System.Drawing.Text;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

internal sealed class TrayMenu : ContextMenuStrip {
    readonly Font menuFont, iconFont;
    readonly int iconSize;
    readonly float dpiScale;
    readonly ToolStripMenuItem pauseItem, startupItem;

    internal TrayMenu(Action settings, Action exit)
        : this(null, null, null, null, settings, exit) {}

    internal TrayMenu(Action screenshot, Action glossary, Action togglePause, Action toggleStartup, Action settings, Action exit) {
        using(var g=CreateGraphics())dpiScale=g.DpiX/96f;
        Func<int,int> px=n=>(int)Math.Round(n*dpiScale);
        Font=menuFont=new Font("Microsoft YaHei UI",10f);
        iconSize=px(20);
        iconFont=new Font("Segoe MDL2 Assets",px(16),FontStyle.Regular,GraphicsUnit.Pixel);
        ImageScalingSize=new Size(iconSize,iconSize);
        Padding=new Padding(px(4),px(5),px(4),px(5));
        if(SystemInformation.HighContrast) RenderMode=ToolStripRenderMode.System;
        else {
            BackColor=Color.FromArgb(248,251,253);
            ForeColor=Color.FromArgb(31,54,72);
            Renderer=new MenuRenderer(dpiScale);
        }
        MinimumSize=new Size(px(176),0);
        if(screenshot!=null) AddAction("截图翻译",'\uE924',screenshot);
        if(glossary!=null) AddAction("个人术语",'\uE8F1',glossary);
        if(togglePause!=null) pauseItem=AddAction("暂停快捷键",'\uE769',togglePause);
        if(toggleStartup!=null) startupItem=AddAction("开机自启",'\uE739',toggleStartup);
        AddAction("设置",'\uE713',settings);
        AddAction("退出",'\uE7E8',exit);
    }

    Bitmap RenderGlyph(char glyph) {
        var raw=new Bitmap(iconSize,iconSize);
        using(var g=Graphics.FromImage(raw))
        using(var brush=new SolidBrush(SystemInformation.HighContrast?SystemColors.MenuText:Color.FromArgb(56,93,119)))
        using(var format=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center}){
            g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
            g.DrawString(glyph.ToString(),iconFont,brush,new RectangleF(0,0,iconSize,iconSize),format);
        }
        int minY=iconSize, maxY=-1;
        for(int y=0;y<iconSize;y++)
            for(int x=0;x<iconSize;x++)
                if(raw.GetPixel(x,y).A>20) { if(y<minY) minY=y; if(y>maxY) maxY=y; }
        if(maxY<minY) return raw;
        var icon=new Bitmap(iconSize,iconSize);
        int h=maxY-minY+1;
        int targetY=(iconSize-h)/2;
        using(var g=Graphics.FromImage(icon))
            g.DrawImage(raw,new Rectangle(0,targetY,iconSize,h),new Rectangle(0,minY,iconSize,h),GraphicsUnit.Pixel);
        raw.Dispose();
        return icon;
    }

    ToolStripMenuItem AddAction(string label,char glyph,Action action){
        var icon=RenderGlyph(glyph);
        var item=new ToolStripMenuItem(label,icon,(s,e)=>{ if(action!=null) action(); }){
            AutoSize=false,Size=new Size(MinimumSize.Width-2,(int)Math.Round(35*dpiScale))
        };
        item.Disposed+=(s,e)=>{ if(item.Image!=null) item.Image.Dispose(); };
        Items.Add(item);
        return item;
    }

    void UpdateItem(ToolStripMenuItem item,string label,char glyph) {
        if(item==null) return;
        item.Text=label;
        var old=item.Image;
        item.Image=RenderGlyph(glyph);
        if(old!=null) old.Dispose();
    }

    internal void RefreshState(bool paused, bool autostart) {
        UpdateItem(pauseItem, paused ? "恢复快捷键" : "暂停快捷键", paused ? '\uE768' : '\uE769');
        UpdateItem(startupItem, autostart ? "开机自启（已开）" : "开机自启", autostart ? '\uE73E' : '\uE739');
    }

    protected override void Dispose(bool disposing){
        base.Dispose(disposing);
        if(disposing){menuFont.Dispose();iconFont.Dispose();}
    }

    sealed class MenuRenderer : ToolStripProfessionalRenderer {
        readonly int iconLeft, textLeft;
        internal MenuRenderer(float scale) : base(new MenuColors()) {
            iconLeft=(int)Math.Round(12*scale);
            textLeft=iconLeft+(int)Math.Round(30*scale);
        }
        protected override void OnRenderItemImage(ToolStripItemImageRenderEventArgs e){
            if(e.Image==null)return;
            var size=e.ToolStrip.ImageScalingSize;
            e.Graphics.DrawImage(e.Image,new Rectangle(iconLeft,(e.Item.Height-size.Height)/2,size.Width,size.Height));
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e){
            e.TextRectangle=new Rectangle(textLeft,0,e.Item.Width-textLeft,e.Item.Height-2);
            e.TextFormat=TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPadding;
            base.OnRenderItemText(e);
        }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e){
            if(!e.Item.Selected)return;
            var bounds=new Rectangle(3,2,Math.Min(e.Item.Width,e.ToolStrip.ClientSize.Width-e.Item.Bounds.Left)-6,e.Item.Height-4);
            int d=Math.Min(12,bounds.Height);
            using(var path=new GraphicsPath())
            using(var fill=new SolidBrush(ColorTable.MenuItemSelected)){
                path.AddArc(bounds.Left,bounds.Top,d,d,180,90);
                path.AddArc(bounds.Right-d,bounds.Top,d,d,270,90);
                path.AddArc(bounds.Right-d,bounds.Bottom-d,d,d,0,90);
                path.AddArc(bounds.Left,bounds.Bottom-d,d,d,90,90);
                path.CloseFigure();
                var state=e.Graphics.Save();
                e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
                e.Graphics.FillPath(fill,path);
                e.Graphics.Restore(state);
            }
        }
    }

    sealed class MenuColors : ProfessionalColorTable {
        static readonly Color paper=Color.FromArgb(248,251,253);
        public override Color ToolStripDropDownBackground {get{return paper;}}
        public override Color ImageMarginGradientBegin {get{return paper;}}
        public override Color ImageMarginGradientMiddle {get{return paper;}}
        public override Color ImageMarginGradientEnd {get{return paper;}}
        public override Color MenuItemSelected {get{return Color.FromArgb(222,237,247);}}
        public override Color MenuItemBorder {get{return Color.FromArgb(191,215,231);}}
        public override Color MenuBorder {get{return Color.FromArgb(191,209,221);}}
        public override Color SeparatorDark {get{return Color.FromArgb(209,223,232);}}
        public override Color SeparatorLight {get{return paper;}}
    }
}
