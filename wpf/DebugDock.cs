using System;
using System.Collections.Generic;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AurixDesktop
{
    // The editor is a permanent leaf. Tool tabs can share a leaf or split any existing leaf.
    internal sealed class DebugDock : Grid
    {
        public sealed class Layout
        {
            public string[] Tabs;
            public string Active;
            public Layout First,Second;
            public bool Rows;
            public double Share;
            [ScriptIgnore] public WpfTabs Group;
            [ScriptIgnore] public Grid Split;
        }
        const string Editor="@editor";
        readonly WpfTabs documents;
        readonly Dictionary<string,UIElement> views=new Dictionary<string,UIElement>();
        readonly List<WpfTabs> groups=new List<WpfTabs>();
        readonly Border preview=new Border{IsHitTestVisible=false,Background=WpfUi.Brush("#393D98E6"),BorderBrush=WpfUi.Blue,
            BorderThickness=new Thickness(2),HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top,Visibility=Visibility.Collapsed};
        Layout root;
        WpfTabs maximized;
        TabDrag activeDrag;
        Panel previousParent;
        readonly JavaScriptSerializer serializer=new JavaScriptSerializer{RecursionLimit=32,MaxJsonLength=16384};
        public event Action Changed;
        public DebugDock(WpfTabs editor)
        {
            documents=editor;Wire(documents);
            ClipToBounds=true;Background=WpfUi.Window;
            AllowDrop=true;
            PreviewDragEnter+=(s,e)=>Drag(e,false);
            PreviewDragOver+=(s,e)=>Drag(e,false);
            PreviewDrop+=(s,e)=>Drag(e,true);
            PreviewDragLeave+=(s,e)=>{if(!new Rect(RenderSize).Contains(e.GetPosition(this)))preview.Visibility=Visibility.Collapsed;};
        }
        public void Register(string key,UIElement view){views.Add(key,view);}
        static Layout Leaf(params string[] tabs){return new Layout{Tabs=tabs,Active=tabs[0]};}
        static Layout Branch(bool rows,double share,Layout first,Layout second)
        {
            return new Layout{Rows=rows,Share=share,First=first,Second=second};
        }
        static Layout Default()
        {
            var left=Leaf("Project","Debug");
            var right=Leaf("Expressions","Registers","SFR","Variables","Breakpoints");
            var top=Branch(false,0.17,left,Branch(false,0.585,Leaf(Editor),right));
            return Branch(true,0.75,top,Branch(false,0.655,Leaf("Console"),Leaf("Outline","Disassembly","Flash / RAM")));
        }
        bool Valid(Layout node,HashSet<string> seen)
        {
            if(node==null)return false;
            if(node.Tabs==null)return node.Share>0&&node.Share<1&&Valid(node.First,seen)&&Valid(node.Second,seen);
            if(node.First!=null||node.Second!=null||node.Tabs.Length==0||!node.Tabs.Contains(node.Active))return false;
            return node.Tabs.All(k=>k!=null&&(k==Editor?node.Tabs.Length==1:views.ContainsKey(k))&&seen.Add(k));
        }
        public void Restore(string saved)
        {
            Layout layout=null;
            if(!String.IsNullOrEmpty(saved))
            {
                try
                {
                    var candidate=serializer.Deserialize<Layout>(saved);
                    var seen=new HashSet<string>();
                    if(Valid(candidate,seen)&&seen.Count==views.Count+1)layout=candidate;
                }
                catch(ArgumentException){}catch(InvalidOperationException){}catch(FormatException){}catch(OverflowException){}
            }
            Apply(layout??Default());
        }
        public string Save(){Capture(root);return serializer.Serialize(root);}
        void Capture(Layout node)
        {
            if(node.Group!=null)
            {
                if(node.Group!=documents){node.Active=node.Group.Selected;node.Tabs=node.Group.Keys;}
                return;
            }
            var grid=node.Split;
            double a=node.Rows?grid.RowDefinitions[0].Height.Value:grid.ColumnDefinitions[0].Width.Value;
            double b=node.Rows?grid.RowDefinitions[2].Height.Value:grid.ColumnDefinitions[2].Width.Value;
            if(a>0&&b>0)node.Share=a/(a+b);
            Capture(node.First);Capture(node.Second);
        }
        public WpfTabs Find(string key){return groups.FirstOrDefault(g=>g!=documents&&g.Contains(key));}
        public void Show(string key)
        {
            var group=Find(key);
            if(group==null)return;
            Reveal(group);group.Select(key);
        }
        public void Reveal(WpfTabs group){if(maximized!=null&&maximized!=group)Zoom(maximized);}
        void Notify(){if(Changed!=null)Changed();}
        void Wire(WpfTabs tabs)
        {
            tabs.ToggleZoom+=()=>Zoom(tabs);
            tabs.DragTab+=key=>{
                if(maximized!=null)Zoom(maximized);
                activeDrag=new TabDrag{From=tabs,Key=key};
                try{DragDrop.DoDragDrop(tabs,new DataObject("AurixTool.DebugTab",true),DragDropEffects.Move);}
                finally{activeDrag=null;preview.Visibility=Visibility.Collapsed;}
            };
            if(tabs!=documents)tabs.SelectedChanged+=key=>Notify();
        }
        internal void Zoom(WpfTabs tabs)
        {
            if(maximized!=null)
            {
                var old=maximized;Children.Remove(old);previousParent.Children.Add(old);
                root.Split.Visibility=Visibility.Visible;old.SetZoom(false);maximized=null;
                if(old==tabs){Notify();return;}
            }
            maximized=tabs;previousParent=(Panel)tabs.Parent;previousParent.Children.Remove(tabs);
            root.Split.Visibility=Visibility.Collapsed;Children.Add(tabs);tabs.SetZoom(true);
            WpfUi.Reveal(tabs);Notify();
        }
        void Apply(Layout tree)
        {
            if(maximized!=null)Zoom(maximized);
            foreach(var group in groups)if(group!=documents)group.DetachViews();
            if(documents.Parent is Panel)((Panel)documents.Parent).Children.Remove(documents);
            groups.Clear();Children.Clear();root=tree;
            Children.Add(Build(root));Children.Add(preview);
            Notify();
        }
        FrameworkElement Build(Layout node)
        {
            if(node.Tabs!=null)
            {
                var tabs=node.Group=node.Tabs[0]==Editor?documents:new WpfTabs(true);
                if(tabs!=documents)
                {
                    foreach(string name in node.Tabs)tabs.Add(name,views[name]);
                    tabs.Select(node.Active);Wire(tabs);
                }
                groups.Add(tabs);return tabs;
            }
            var grid=node.Split=new Grid{ClipToBounds=true};
            var split=new GridSplitter{Background=WpfUi.Line,HorizontalAlignment=HorizontalAlignment.Stretch,
                VerticalAlignment=VerticalAlignment.Stretch,ResizeBehavior=GridResizeBehavior.PreviousAndNext,
                ResizeDirection=node.Rows?GridResizeDirection.Rows:GridResizeDirection.Columns,
                ShowsPreview=true,Focusable=false};
            split.MouseEnter+=(s,e)=>split.Background=WpfUi.Blue;
            split.MouseLeave+=(s,e)=>split.Background=WpfUi.Line;
            var a=Build(node.First);var b=Build(node.Second);
            double share=Math.Max(0.04,Math.Min(0.96,node.Share));
            var first=new GridLength(share,GridUnitType.Star);var second=new GridLength(1-share,GridUnitType.Star);
            if(node.Rows)
            {
                grid.RowDefinitions.Add(new RowDefinition{Height=first,MinHeight=74});
                grid.RowDefinitions.Add(new RowDefinition{Height=new GridLength(5)});
                grid.RowDefinitions.Add(new RowDefinition{Height=second,MinHeight=74});
                SetRow(split,1);SetRow(b,2);
            }
            else
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition{Width=first,MinWidth=115});
                grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(5)});
                grid.ColumnDefinitions.Add(new ColumnDefinition{Width=second,MinWidth=115});
                SetColumn(split,1);SetColumn(b,2);
            }
            SetColumn(a,0);SetRow(a,0);
            if(node.Rows)SetColumn(b,0);else SetRow(b,0);
            grid.Children.Add(a);grid.Children.Add(split);grid.Children.Add(b);
            return grid;
        }
        sealed class TabDrag {public WpfTabs From;public string Key;}
        void Drag(DragEventArgs e,bool drop)
        {
            var drag=activeDrag;
            if(drag==null)return;
            e.Handled=true;
            e.Effects=PlaceTab(drag.From,drag.Key,e.GetPosition(this),drop)?DragDropEffects.Move:DragDropEffects.None;
        }
        internal bool PlaceTab(WpfTabs from,string key,Point position,bool drop)
        {
            preview.Visibility=Visibility.Collapsed;
            var target=groups.FirstOrDefault(g=>new Rect(g.RenderSize).Contains(TranslatePoint(position,g)));
            if(target==null||from==documents&&target!=documents)return false;
            var p=TranslatePoint(position,target);var rect=new Rect(target.RenderSize);
            Dock? edge=null;
            bool header=p.Y<31;
            if(!header&&from!=documents)
            {
                double x=p.X/rect.Width,y=p.Y/rect.Height;
                double nearest=Math.Min(Math.Min(x,1-x),Math.Min(y,1-y));
                if(nearest<0.24||target==documents)
                {
                    edge=nearest==x?Dock.Left:nearest==1-x?Dock.Right:nearest==y?Dock.Top:Dock.Bottom;
                    if(target==from&&target.Keys.Length==1)return false;
                    if(edge==Dock.Left||edge==Dock.Right)
                    {
                        if(rect.Width<235)return false;
                        rect.Width*=0.35;if(edge==Dock.Right)rect.X=target.ActualWidth-rect.Width;
                    }
                    else
                    {
                        if(rect.Height<153)return false;
                        rect.Height*=0.35;if(edge==Dock.Bottom)rect.Y=target.ActualHeight-rect.Height;
                    }
                }
            }
            if(target==documents&&from!=documents&&!edge.HasValue)return false;
            int index=header?target.InsertionAt(p.X):target.Keys.Length;
            if(header)
            {
                rect=new Rect(Math.Max(0,Math.Min(target.ActualWidth-4,target.InsertionX(index)-2)),0,4,31);
            }
            if(drop){MoveTab(from,key,target,index,edge);return true;}
            var origin=target.TranslatePoint(rect.TopLeft,this);
            preview.Margin=new Thickness(origin.X,origin.Y,0,0);
            preview.Width=rect.Width;preview.Height=rect.Height;preview.Visibility=Visibility.Visible;
            return true;
        }
        void MoveTab(WpfTabs from,string key,WpfTabs to,int index,Dock? edge)
        {
            if(!edge.HasValue&&from==to){to.Reorder(key,index);return;}
            if(edge.HasValue&&from==to&&from.Keys.Length==1)return;
            if(from==documents||(!edge.HasValue&&to==documents))return;
            Capture(root);
            Apply(Move(root,from,key,to,index,edge));
        }
        static Layout Move(Layout node,WpfTabs from,string key,WpfTabs to,int index,Dock? edge)
        {
            if(node.Group==null)
            {
                var a=Move(node.First,from,key,to,index,edge);
                var b=Move(node.Second,from,key,to,index,edge);
                if(a==null||b==null)return a??b;
                return Branch(node.Rows,node.Share,a,b);
            }
            if(node.Group==from)
            {
                node.Tabs=node.Tabs.Where(k=>k!=key).ToArray();
                if(node.Tabs.Length==0)return null;
                if(node.Active==key)node.Active=node.Tabs[0];
            }
            if(node.Group!=to)return node;
            if(edge.HasValue)
            {
                bool rows=edge==Dock.Top||edge==Dock.Bottom;
                return edge==Dock.Left||edge==Dock.Top?Branch(rows,0.35,Leaf(key),node):Branch(rows,0.65,node,Leaf(key));
            }
            var keys=node.Tabs.ToList();keys.Insert(index,key);node.Tabs=keys.ToArray();node.Active=key;
            return node;
        }
    }
}
