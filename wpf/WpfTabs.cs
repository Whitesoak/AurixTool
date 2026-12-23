using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace AurixDesktop
{
    internal sealed class WpfTabs : Grid
    {
        public event Action<string> SelectedChanged,PageClosed,DragTab;
        public event Action ToggleZoom;
        readonly StackPanel headers=new StackPanel{Orientation=Orientation.Horizontal};
        readonly Grid body=new Grid{ClipToBounds=true};
        readonly ScrollViewer scroll;
        readonly Button more,zoom;
        readonly bool debug;
        readonly Dictionary<string,UIElement> pages=new Dictionary<string,UIElement>(StringComparer.OrdinalIgnoreCase);
        public string Selected {get;private set;}
        public string[] Keys {get{return headers.Children.Cast<Button>().Select(b=>(string)b.Tag).ToArray();}}
        public bool Contains(string key){return pages.ContainsKey(key);}
        public WpfTabs(bool debug=false)
        {
            this.debug=debug;
            ClipToBounds=true;
            RowDefinitions.Add(new RowDefinition{Height=new GridLength(debug?31:36)});
            RowDefinitions.Add(new RowDefinition());
            var bar=new DockPanel{Background=WpfUi.Side};
            zoom=DebugIcons.Button("Expand","Maximize / restore view · double-click tab",null,13);
            zoom.Visibility=debug?Visibility.Visible:Visibility.Collapsed;
            zoom.Click+=(s,e)=>{if(ToggleZoom!=null)ToggleZoom();};
            DockPanel.SetDock(zoom,Dock.Right);bar.Children.Add(zoom);
            more=DebugIcons.Button("More","Show all tabs",null,13);
            more.Visibility=Visibility.Collapsed;
            more.Click+=(s,e)=>{
                var menu=new ContextMenu{PlacementTarget=more,Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom};
                foreach(string key in Keys)
                {
                    var row=new MenuItem{Header=System.IO.Path.IsPathRooted(key)?System.IO.Path.GetFileName(key):key,ToolTip=key,IsChecked=key==Selected};
                    row.Click+=(o,a)=>Select(key);menu.Items.Add(row);
                }
                menu.IsOpen=true;
            };
            DockPanel.SetDock(more,Dock.Right);bar.Children.Add(more);
            scroll=new ScrollViewer{Content=headers,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false};
            scroll.PreviewMouseWheel+=(s,e)=>{if(scroll.ScrollableWidth>0){scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset-Math.Sign(e.Delta)*100);e.Handled=true;}};
            scroll.ScrollChanged+=(s,e)=>{
                if(e.ExtentWidthChange==0&&e.ViewportWidthChange==0)return;
                more.Visibility=scroll.ExtentWidth>bar.ActualWidth-(debug?zoom.ActualWidth:0)+0.5?Visibility.Visible:Visibility.Collapsed;
                ShowHeader();
            };
            bar.Children.Add(scroll);
            Children.Add(new Border{BorderBrush=WpfUi.Line,BorderThickness=new Thickness(0,0,0,1),Child=bar});
            SetRow(body,1);Children.Add(body);
        }
        public void DetachViews()
        {
            body.Children.Clear();pages.Clear();headers.Children.Clear();Selected=null;
        }
        public void SetZoom(bool value){zoom.Content=DebugIcons.Icon(value?"Restore":"Expand",13);}
        public void Add(string key,UIElement content,bool closeable=false,string header=null,int index=-1)
        {
            if(pages.ContainsKey(key)){Select(key);return;}
            var button=WpfUi.Button(header??key);
            button.Tag=key;button.MinHeight=0;button.Margin=new Thickness(0);button.FontSize=debug?12:13;
            button.Padding=new Thickness(debug?7:14,0,debug?7:14,2);
            button.FontWeight=FontWeights.Normal;
            button.BorderThickness=new Thickness(0,2,0,0);button.BorderBrush=Brushes.Transparent;
            button.Background=WpfUi.Side;button.Foreground=WpfUi.Muted;
            button.ToolTip=key+(debug?"\nDrag to move · Double-click to maximize":"");
            if(debug)
            {
                var title=DebugIcons.Caption(closeable?"File":key,header??key,14);
                if(closeable)title.Children.Add(new TextBlock{Text="×",FontSize=15,Margin=new Thickness(9,0,0,0),VerticalAlignment=VerticalAlignment.Center});
                button.Content=title;
            }
            else if(closeable)button.Content=(header??key)+"  ×";
            Point down=new Point();bool close=false;
            button.PreviewMouseLeftButtonDown+=(s,e)=>{
                down=e.GetPosition(button);close=closeable&&down.X>=button.ActualWidth-21;
                if(e.ClickCount==2&&!close&&ToggleZoom!=null){Select(key);ToggleZoom();e.Handled=true;}
            };
            button.PreviewMouseMove+=(s,e)=>{
                if(DragTab==null||close||!button.IsMouseCaptured||e.LeftButton!=MouseButtonState.Pressed)return;
                var offset=e.GetPosition(button)-down;
                if(Math.Abs(offset.X)<SystemParameters.MinimumHorizontalDragDistance&&Math.Abs(offset.Y)<SystemParameters.MinimumVerticalDragDistance)return;
                button.ReleaseMouseCapture();DragTab(key);e.Handled=true;
            };
            button.MouseEnter+=(s,e)=>{if(Selected!=key)button.Background=WpfUi.Brush("#2B333D");};
            button.MouseLeave+=(s,e)=>{if(Selected!=key)button.Background=WpfUi.Side;};
            button.Click+=(s,e)=>{if(close&&Mouse.LeftButton==MouseButtonState.Released&&Mouse.GetPosition(button).X>=button.ActualWidth-21)Remove(key);else Select(key);close=false;};
            if(closeable)button.MouseDown+=(s,e)=>{if(e.ChangedButton==MouseButton.Middle){e.Handled=true;Remove(key);}};
            headers.Children.Insert(index<0?headers.Children.Count:index,button);
            pages.Add(key,content);content.Visibility=Visibility.Collapsed;body.Children.Add(content);
            if(Selected==null)Select(key);
        }
        Button Header(string key){return headers.Children.Cast<Button>().FirstOrDefault(b=>String.Equals((string)b.Tag,key,StringComparison.OrdinalIgnoreCase));}
        void ShowHeader()
        {
            var active=Header(Selected);
            if(active!=null&&active.IsVisible)active.BringIntoView();
        }
        public void Select(string key)
        {
            UIElement page;if(key==null||!pages.TryGetValue(key,out page))return;
            var button=Header(key);
            key=(string)button.Tag;
            if(Selected==key){ShowHeader();return;}
            if(Selected!=null)
            {
                pages[Selected].Visibility=Visibility.Collapsed;
                var old=Header(Selected);old.Background=WpfUi.Side;old.Foreground=WpfUi.Muted;old.BorderBrush=Brushes.Transparent;
            }
            Selected=key;
            button.Background=WpfUi.Editor;button.Foreground=WpfUi.Ink;button.BorderBrush=WpfUi.Blue;
            page.Visibility=Visibility.Visible;
            WpfUi.Reveal(page);
            if(IsLoaded)Dispatcher.BeginInvoke(new Action(ShowHeader),System.Windows.Threading.DispatcherPriority.Loaded);
            if(SelectedChanged!=null)SelectedChanged(key);
        }
        public int InsertionAt(double x)
        {
            int index=0;
            foreach(Button button in headers.Children)
            {
                if(x<button.TranslatePoint(new Point(button.ActualWidth/2,0),this).X)break;
                index++;
            }
            return index;
        }
        public double InsertionX(int index)
        {
            return index==headers.Children.Count?headers.TranslatePoint(new Point(headers.ActualWidth,0),this).X:
                headers.Children[index].TranslatePoint(new Point(),this).X;
        }
        public void Reorder(string key,int index)
        {
            var button=Header(key);
            if(headers.Children.IndexOf(button)<index)index--;
            headers.Children.Remove(button);headers.Children.Insert(index,button);Select(key);
        }
        public void Remove(string key)
        {
            UIElement page;if(!pages.TryGetValue(key,out page))return;
            var header=Header(key);key=(string)header.Tag;int index=headers.Children.IndexOf(header);
            headers.Children.Remove(header);body.Children.Remove(page);pages.Remove(key);
            if(PageClosed!=null)PageClosed(key);
            if(Selected==key)
            {
                Selected=null;
                if(pages.Count>0)Select(Keys[Math.Min(index,pages.Count-1)]);
            }
        }
    }
}
