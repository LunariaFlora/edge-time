using System;
using System.IO;
using System.Diagnostics;
using System.Threading.Tasks;
using NodaTime;
using System.Text.Json;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Line = System.Windows.Shapes.Line;
using System.Globalization;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace EdgeTime;
public class Preferences { public string Zone {get;set;} = "Etc/UTC"; public string ReminderText {get;set;} = "Time to Exercise"; public string RestReminderText {get;set;} = "Rest time is over"; public bool Monday {get;set;} = true; public bool Startup {get;set;} = true; public int A {get;set;} = 25; public int B {get;set;} = 5; public bool Continuous {get;set;} = false; public bool Use12Hour {get;set;} = false; public bool ShowSeconds {get;set;} = false; public bool LeftEdge {get;set;} = false; public double Vertical {get;set;} = 0.5; }
public partial class MainWindow : Window {
 [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p); [StructLayout(LayoutKind.Sequential)] struct POINT { public int X,Y; }
 [StructLayout(LayoutKind.Sequential)] struct RECT {public int Left,Top,Right,Bottom;}
 [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h,out RECT r);
 [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int id,MouseHook proc,IntPtr module,uint thread);
 [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
 [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook,int code,IntPtr wParam,IntPtr lParam);
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern IntPtr GetModuleHandle(string? module);
 delegate IntPtr MouseHook(int code,IntPtr wParam,IntPtr lParam);
 MouseHook? mouseHookCallback; IntPtr mouseHook;
 void WatchOutsideClicks(){if(mouseHook!=IntPtr.Zero)return;mouseHookCallback=OnGlobalMouse;mouseHook=SetWindowsHookEx(14,mouseHookCallback,GetModuleHandle(null),0);}
 void StopWatchingClicks(){if(mouseHook!=IntPtr.Zero)UnhookWindowsHookEx(mouseHook);mouseHook=IntPtr.Zero;mouseHookCallback=null;}
 IntPtr OnGlobalMouse(int code,IntPtr wParam,IntPtr lParam){if(code>=0&&expanded&&!settingsOpen&&(wParam.ToInt64()==0x201||wParam.ToInt64()==0x204||wParam.ToInt64()==0x207)){var point=Marshal.PtrToStructure<POINT>(lParam);if(GetWindowRect(new WindowInteropHelper(this).Handle,out var rect)&&(point.X<rect.Left||point.X>=rect.Right||point.Y<rect.Top||point.Y>=rect.Bottom))Dispatcher.BeginInvoke(new Action(()=>{if(expanded&&!settingsOpen)Collapse();}));}return CallNextHookEx(mouseHook,code,wParam,lParam);}
 readonly string dataPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"EdgeTime","settings.json");
 Preferences prefs = new(); Forms.NotifyIcon? tray; Window? tab; TextBlock? tabTime,tabDate; DispatcherTimer tick=new(){Interval=TimeSpan.FromMilliseconds(400)}; long deadlineTicks; TimeSpan remaining; readonly NetworkClock clock=new(); TextBlock? calibrationStatus; bool calibrating; System.Windows.Point tabDownPoint; bool tabPressArmed,tabDragging; bool running, expanded, settingsOpen, initialized, setupDone, transitioning; int stage=0; DateTime lastInside=DateTime.Now; Window? reminder; TextBlock? reminderTextBlock; DateTime? displayedToday; DateTime calendarMonth; GlassBackdrop? mainGlass; Action<string>? reminderHook = null;
 public MainWindow(){ InitializeComponent(); LoadPreferences(); prefs.Zone=NetworkClock.NormalizeZone(prefs.Zone); MinutesB.Text=prefs.B.ToString(); Continuous.IsChecked=prefs.Continuous; initialized=true; ApplyMode(); remaining=TimeSpan.FromMinutes(prefs.A); UpdateCountdown(); Loaded+=OnLoaded; Deactivated+=(_,_)=>{if(expanded&&!settingsOpen) Collapse();}; Closing+=(_,e)=>{if(tray!=null){e.Cancel=true; Collapse();}}; }
 void LoadPreferences(){try { if(File.Exists(dataPath)) prefs=JsonSerializer.Deserialize<Preferences>(File.ReadAllText(dataPath))??new(); } catch {} prefs.A=Math.Clamp(prefs.A,1,999); prefs.B=Math.Clamp(prefs.B,1,999); }
 void Save(){try {Directory.CreateDirectory(Path.GetDirectoryName(dataPath)!); File.WriteAllText(dataPath,JsonSerializer.Serialize(prefs));}catch{}}
 void OnLoaded(object sender,RoutedEventArgs e){
  if(setupDone)return; setupDone=true;
  var iconPath=Path.Combine(AppContext.BaseDirectory,"alarm.ico"); tray=new Forms.NotifyIcon{Icon=File.Exists(iconPath)?new Drawing.Icon(iconPath):Drawing.SystemIcons.Application,Text="Edge Time",Visible=true};
  var menu=new Forms.ContextMenuStrip(); menu.Items.Add("打开",null,(_,_)=>Expand()); menu.Items.Add("设置",null,(_,_)=>ShowSettings()); menu.Items.Add("退出",null,(_,_)=>Quit()); tray.ContextMenuStrip=menu; tray.DoubleClick+=(_,_)=>Expand();
  tabTime=new TextBlock{Foreground=Brush("#FFFFFF"),FontSize=15,LineHeight=16,FontWeight=FontWeights.Bold,HorizontalAlignment=HorizontalAlignment.Center,TextAlignment=TextAlignment.Center}; tabDate=new TextBlock{FontSize=10,FontWeight=FontWeights.SemiBold,Foreground=Brush("#FFFFFF"),HorizontalAlignment=HorizontalAlignment.Center,TextAlignment=TextAlignment.Center,Margin=new Thickness(0,3,0,0)};
  // A fully clear layered window would pass clicks through the gaps between glyphs.
  // Keep one alpha step for dragging and put contrast on the text alone.
  var stack=new StackPanel{
   VerticalAlignment=VerticalAlignment.Center,
   Effect=new System.Windows.Media.Effects.DropShadowEffect{
    Color=Colors.Black,Opacity=1,BlurRadius=2.5,ShadowDepth=0.4,Direction=270
   }
  };
  stack.Children.Add(tabTime);
  stack.Children.Add(tabDate);
  tab=new Window{Width=37,Height=84,WindowStyle=WindowStyle.None,AllowsTransparency=true,Background=Brushes.Transparent,ShowInTaskbar=false,ShowActivated=false,Topmost=true,ResizeMode=ResizeMode.NoResize,Content=new Border{Background=Brush("#01000000"),BorderThickness=new Thickness(0),CornerRadius=new CornerRadius(14),Child=stack}};
  tab.SourceInitialized+=(_,_)=>DesktopVisibility.ToolWindow(tab);tab.MouseLeftButtonDown+=TabDown;tab.MouseMove+=TabMove;tab.MouseLeftButtonUp+=TabUp;PlaceTab();tab.Show();SetStartup(prefs.Startup);Hide();tick.Tick+=Tick;tick.Start();UpdateClock();SystemEvents.PowerModeChanged+=PowerModeChanged;_ = SyncClockAsync(); }
 void TabDown(object sender,MouseButtonEventArgs e){if(tab==null)return;tabDownPoint=e.GetPosition(tab);tabPressArmed=true;tabDragging=false;tab.CaptureMouse();e.Handled=true;}
 void TabMove(object sender,MouseEventArgs e){if(tab==null||!tabPressArmed||tabDragging||e.LeftButton!=MouseButtonState.Pressed)return;var p=e.GetPosition(tab);if(Math.Abs(p.X-tabDownPoint.X)<4&&Math.Abs(p.Y-tabDownPoint.Y)<4)return;tabDragging=true;tab.ReleaseMouseCapture();try{tab.DragMove();}catch(InvalidOperationException){}var area=SystemParameters.WorkArea;prefs.LeftEdge=tab.Left+tab.Width/2<area.Left+area.Width/2;prefs.Vertical=Math.Clamp((tab.Top-area.Top)/(area.Height-tab.Height),0,1);PlaceTab();Save();tabPressArmed=false;tabDragging=false;}
 void TabUp(object sender,MouseButtonEventArgs e){if(tab==null)return;bool open=tabPressArmed&&!tabDragging;tabPressArmed=false;tab.ReleaseMouseCapture();if(open)Expand();e.Handled=true;}
 void PowerModeChanged(object sender,PowerModeChangedEventArgs e){if(e.Mode==PowerModes.Resume)Dispatcher.BeginInvoke(new Action(()=>{_ = SyncClockAsync();}));}
 async Task SyncClockAsync(){if(calibrating)return;calibrating=true;SetCalibrationStatus("正在联网校准…");try{var source=await clock.CalibrateAsync().ConfigureAwait(false);await Dispatcher.InvokeAsync(()=>{UpdateClock();SetCalibrationStatus("已联网校准 · "+source);});}catch{if(!Dispatcher.HasShutdownStarted)await Dispatcher.InvokeAsync(()=>SetCalibrationStatus(clock.Calibrated?"校准失败，继续使用本次已校准时间":"尚未校准 · 请检查网络后重试"));}finally{if(!Dispatcher.HasShutdownStarted)await Dispatcher.InvokeAsync(()=>calibrating=false);}}
 void SetCalibrationStatus(string text){if(calibrationStatus!=null)calibrationStatus.Text=text;}
 static Brush Brush(string color)=>(Brush)new BrushConverter().ConvertFromString(color)!;
 void PlaceTab(){if(tab==null)return; var a=SystemParameters.WorkArea; tab.Left=prefs.LeftEdge?a.Left:a.Right-tab.Width; tab.Top=a.Top+Math.Clamp(prefs.Vertical,0,1)*(a.Height-tab.Height);}
 bool glassAttempted;
 void Expand(){
  if(fullscreenHidden||expanded||transitioning||tab==null)return;
  expanded=true;
  var area=SystemParameters.WorkArea;
  Left=prefs.LeftEdge?area.Left:area.Right-Width;
  Top=Math.Clamp(tab.Top-(Height-tab.Height)/2,area.Top,area.Bottom-Height);
  if(running){remaining=Remaining();UpdateCountdown();}
  ShellBorder.BeginAnimation(OpacityProperty,null);
  Show();
  tab.Hide();
  Activate();
  if(!expanded)return;
  WatchOutsideClicks();
  // Keep text legible from the first frame. Only the panel uses a blur surface.
  if(SystemParameters.ClientAreaAnimation)
   ShellBorder.BeginAnimation(OpacityProperty,new DoubleAnimation(0.65,1,TimeSpan.FromMilliseconds(125)){FillBehavior=FillBehavior.Stop});
  if(!glassAttempted)Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(()=>{
   if(!expanded||glassAttempted||!IsVisible)return;
   glassAttempted=true;
   mainGlass=MakeGlass(this);
  }));
 }
 void Collapse(){
  if(!expanded)return;
  expanded=false;
  StopWatchingClicks();
  PlaceTab();
  void Finish(){
   Hide();
   ShellBorder.BeginAnimation(OpacityProperty,null);
   if(!fullscreenHidden)tab?.Show();
   transitioning=false;
  }
  if(!SystemParameters.ClientAreaAnimation){Finish();return;}
  transitioning=true;
  var fade=new DoubleAnimation(ShellBorder.Opacity,0,TimeSpan.FromMilliseconds(90));
  fade.Completed+=(_,_)=>Finish();
  ShellBorder.BeginAnimation(OpacityProperty,fade);
 }
 void DragHeader(object sender,MouseButtonEventArgs e){ if(e.LeftButton!=MouseButtonState.Pressed)return; BeginAnimation(LeftProperty,null); try{DragMove();}catch(InvalidOperationException){return;} var a=SystemParameters.WorkArea; prefs.LeftEdge=(Left+Width/2)<(a.Left+a.Width/2); Left=prefs.LeftEdge?a.Left:a.Right-Width; Top=Math.Clamp(Top,a.Top,a.Bottom-Height); prefs.Vertical=Math.Clamp((Top+Height/2-(tab?.Height??84)/2-a.Top)/(a.Height-(tab?.Height??84)),0,1); lastInside=DateTime.Now; Save(); }
 GlassBackdrop? MakeGlass(Window window){DesktopVisibility.ToolWindow(window);try{return new GlassBackdrop(window);}catch{if(window==this)ShellBorder.Background=Brush("#EA242424");else if(window.Content is Border border)border.Background=Brush("#EA242424");return null;}}
 TimeSpan Remaining(){return TimeSpan.FromSeconds((deadlineTicks-Stopwatch.GetTimestamp())/(double)Stopwatch.Frequency);}
 void SetTickRate(){
  var interval=TimeSpan.FromMilliseconds(running||prefs.ShowSeconds?200:400);
  if(tick.Interval!=interval)tick.Interval=interval;
 }
 void StartDeadline(TimeSpan value){deadlineTicks=Stopwatch.GetTimestamp()+(long)(value.TotalSeconds*Stopwatch.Frequency);}
 long nextClockRefresh;
 void Tick(object? sender,EventArgs e){
  UpdateFullscreenVisibility();
  if(!fullscreenHidden && Stopwatch.GetTimestamp()>=nextClockRefresh)UpdateClock();
  if(!running)return;
  remaining=Remaining();
  if(remaining>TimeSpan.Zero){
   if(expanded)UpdateCountdownText();
   return;
  }
  running=false;
  remaining=TimeSpan.Zero;
  ShowReminder();
  if(prefs.Continuous){
   stage=1-stage;
   remaining=TimeSpan.FromMinutes(stage==0?prefs.A:prefs.B);
   StartDeadline(remaining);
   running=true;
  }else StartButton.Content="开始";
  UpdateCountdown();
 }
 void UpdateClock(){
  SetTickRate();
  var value=clock.InZone(prefs.Zone);
  // Successful calibration and settings changes also call UpdateClock directly.
  nextClockRefresh=long.MaxValue;
  if(value==null){if(tabTime!=null)tabTime.Text="--\n--";if(tabDate!=null)tabDate.Text="--/--";FullTime.Text="--:--";return;}var now=value.Value;
  long period=prefs.ShowSeconds?TimeSpan.TicksPerSecond:TimeSpan.TicksPerMinute;
  long untilBoundary=period-now.Ticks%period;
  nextClockRefresh=Stopwatch.GetTimestamp()+(long)(untilBoundary/(double)TimeSpan.TicksPerSecond*Stopwatch.Frequency);
  string hours=prefs.Use12Hour?now.ToString("hh"):now.ToString("HH");if(tabTime!=null)tabTime.Text=hours+"\n"+now.ToString("mm")+(prefs.ShowSeconds?"\n"+now.ToString("ss"):"");if(tabDate!=null)tabDate.Text=(prefs.Use12Hour?now.ToString("tt",CultureInfo.InvariantCulture)+"\n":"")+now.ToString("M/d");FullTime.Text=hours+now.ToString(prefs.ShowSeconds?":mm:ss":":mm")+(prefs.Use12Hour?" "+now.ToString("tt",CultureInfo.InvariantCulture):"");FullTime.FontSize=prefs.ShowSeconds&&prefs.Use12Hour?23:28;if(displayedToday!=now.Date){displayedToday=now.Date;if(calendarMonth==default)calendarMonth=new DateTime(now.Year,now.Month,1);RenderCalendar();}}
 void PreviousMonth(object sender,RoutedEventArgs e){calendarMonth=calendarMonth.AddMonths(-1);RenderCalendar();}
 void NextMonth(object sender,RoutedEventArgs e){calendarMonth=calendarMonth.AddMonths(1);RenderCalendar();}
 void RenderCalendar(){if(calendarMonth==default)return;MonthTitle.Text=calendarMonth.ToString("MMM yyyy",CultureInfo.GetCultureInfo("en-US")).ToUpperInvariant();WeekHeader.Children.Clear();CalendarDays.Children.Clear();string[] names=prefs.Monday?new[]{"一","二","三","四","五","六","日"}:new[]{"日","一","二","三","四","五","六"};foreach(var name in names)WeekHeader.Children.Add(new TextBlock{Text=name,Foreground=Brush("#F0F0F0"),FontSize=11,TextAlignment=TextAlignment.Center,VerticalAlignment=VerticalAlignment.Center});int offset=((int)calendarMonth.DayOfWeek-(prefs.Monday?1:0)+7)%7;DateTime first=calendarMonth.AddDays(-offset);for(int i=0;i<42;i++){var date=first.AddDays(i);bool today=displayedToday==date.Date;bool active=date.Month==calendarMonth.Month;var label=new TextBlock{Text=date.Day.ToString(),FontSize=13,FontWeight=today?FontWeights.SemiBold:FontWeights.Normal,VerticalAlignment=VerticalAlignment.Center,TextAlignment=TextAlignment.Center,Foreground=Brush(today?"#202020":active?"#FFFFFF":"#AFFFFFFF")};CalendarDays.Children.Add(new Border{Width=28,Height=24,CornerRadius=new CornerRadius(8),Background=today?Brush("#F5F5F5"):Brushes.Transparent,Child=label});}}
 void UpdateCountdown(){UpdateCountdownText();MinutesB.Text=(stage==0?prefs.B:prefs.A).ToString();SetTimerControls();}
 int lastCountdownSeconds=-1;
 void UpdateCountdownText(){var seconds=Math.Max(0,(int)Math.Ceiling(remaining.TotalSeconds));if(seconds==lastCountdownSeconds)return;lastCountdownSeconds=seconds;CountdownText.Text=$"{seconds/60:00}:{seconds%60:00}";}
 void SetTimerControls(){
  SetTickRate();
  var visible=running?Visibility.Hidden:Visibility.Visible;MinusA.Visibility=visible;PlusA.Visibility=visible;MinusB.Visibility=visible;PlusB.Visibility=visible;TimerTitle.Visibility=visible;ModeArea.Visibility=visible;SecondDuration.Visibility=prefs.Continuous&&!running?Visibility.Visible:Visibility.Hidden;Continuous.IsEnabled=!running;}
 void ModeChanged(object s,RoutedEventArgs e){if(!initialized)return;prefs.Continuous=Continuous.IsChecked==true;ResetTimer(s,e);Save();}
 void ApplyMode(){SetTimerControls();}
 void Adjust(object s,RoutedEventArgs e){var tag=(string)((ButtonBase)s).Tag; var delta=tag.EndsWith("+")?1:-1; bool first=tag[0]=='a'?stage==0:stage!=0; int old=first?prefs.A:prefs.B; int value=Math.Clamp(old+delta,1,999); int applied=value-old; if(first)prefs.A=value;else prefs.B=value; if(tag[0]=='a'&&applied!=0){if(running){deadlineTicks+=(long)(applied*60d*Stopwatch.Frequency);remaining=Remaining();}else remaining=TimeSpan.FromMinutes(value);if(remaining<TimeSpan.Zero)remaining=TimeSpan.Zero;} UpdateCountdown(); Save();}
 void ToggleTimer(object s,RoutedEventArgs e){if(running){remaining=Remaining();if(remaining<TimeSpan.Zero)remaining=TimeSpan.Zero;running=false;StartButton.Content="继续";SetTimerControls();}else{if(remaining<=TimeSpan.Zero){stage=0;remaining=TimeSpan.FromMinutes(prefs.A);} StartDeadline(remaining);running=true;StartButton.Content="暂停";UpdateCountdown();}}
 void ResetTimer(object s,RoutedEventArgs e){running=false;stage=0;remaining=TimeSpan.FromMinutes(prefs.A);StartButton.Content="开始";UpdateCountdown();}
 void SwitchPage(object s,RoutedEventArgs e){bool timer=TimerPage.Visibility==Visibility.Visible; TimerPage.Visibility=timer?Visibility.Collapsed:Visibility.Visible; CalendarPage.Visibility=timer?Visibility.Visible:Visibility.Collapsed;}
 void OpenSettings(object s,RoutedEventArgs e)=>ShowSettings();
 void ShowSettings(){if(settingsOpen)return;settingsOpen=true;var w=new Window{Title="Edge Time · 设置",Width=440,Height=620,WindowStartupLocation=WindowStartupLocation.CenterScreen,WindowStyle=WindowStyle.None,AllowsTransparency=true,Background=Brushes.Transparent,Foreground=Brushes.White,ResizeMode=ResizeMode.NoResize,ShowInTaskbar=true};var panel=new StackPanel{Margin=new Thickness(24,0,24,22)};panel.Children.Add(new TextBlock{Text="时区（IANA）",Margin=new Thickness(0,16,0,7)});var zones=new ComboBox{Style=(Style)Application.Current.FindResource("SettingsCombo"),ItemsSource=DateTimeZoneProviders.Tzdb.Ids,IsEditable=true,IsTextSearchEnabled=true,SelectedItem=prefs.Zone,MinHeight=30};panel.Children.Add(zones);var preview=new TextBlock{Foreground=Brush("#EEEEEE"),FontSize=13,Margin=new Thickness(0,7,0,0)};panel.Children.Add(preview);void RefreshPreview(){var id=zones.Text.Trim();if(DateTimeZoneProviders.Tzdb.GetZoneOrNull(id)==null){preview.Text="请选择有效的时区";return;}var time=clock.InZone(id);preview.Text=time.HasValue?time.Value.ToString("yyyy-MM-dd  HH:mm:ss  zzz",CultureInfo.InvariantCulture):"时间尚未校准";}var previewTimer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};previewTimer.Tick+=(_,_)=>RefreshPreview();zones.SelectionChanged+=(_,_)=>Dispatcher.BeginInvoke(new Action(RefreshPreview));zones.AddHandler(TextBoxBase.TextChangedEvent,new TextChangedEventHandler((_,_)=>RefreshPreview()));previewTimer.Start();RefreshPreview();
 calibrationStatus=new TextBlock{Text=calibrating?"正在联网校准…":clock.Calibrated?"已联网校准 · "+clock.Source:"尚未校准 · 请联网校准",Foreground=Brush("#DDDDDD"),FontSize=12,Margin=new Thickness(0,14,0,6)};panel.Children.Add(calibrationStatus);var calibrate=new Button{Content="联网校准时间",HorizontalAlignment=HorizontalAlignment.Left,Background=Brush("#22FFFFFF"),Padding=new Thickness(12,6,12,6)};calibrate.Click+=async(_,_)=>await SyncClockAsync();panel.Children.Add(calibrate);
 var monday=new CheckBox{Style=(Style)Application.Current.FindResource("SettingsCheck"),Content="日历从星期一开始",IsChecked=prefs.Monday,Foreground=Brushes.White,Margin=new Thickness(0,16,0,0)};panel.Children.Add(monday);var twelve=new CheckBox{Style=(Style)Application.Current.FindResource("SettingsCheck"),Content="使用 12 小时制",IsChecked=prefs.Use12Hour,Foreground=Brushes.White,Margin=new Thickness(0,12,0,0)};panel.Children.Add(twelve);var seconds=new CheckBox{Style=(Style)Application.Current.FindResource("SettingsCheck"),Content="显示秒数",IsChecked=prefs.ShowSeconds,Foreground=Brushes.White,Margin=new Thickness(0,12,0,0)};panel.Children.Add(seconds);var startup=new CheckBox{Style=(Style)Application.Current.FindResource("SettingsCheck"),Content="开机自动启动",IsChecked=prefs.Startup,Foreground=Brushes.White,Margin=new Thickness(0,12,0,0)};panel.Children.Add(startup);panel.Children.Add(new TextBlock{Text="第一段结束提醒",Margin=new Thickness(0,16,0,6)});var firstReminder=new TextBox{Style=(Style)Application.Current.FindResource("SettingsInput"),Text=prefs.ReminderText,MaxLength=100,MinHeight=28,FocusVisualStyle=null};panel.Children.Add(firstReminder);panel.Children.Add(new TextBlock{Text="休息段结束提醒",Margin=new Thickness(0,12,0,6)});var restReminder=new TextBox{Style=(Style)Application.Current.FindResource("SettingsInput"),Text=prefs.RestReminderText,MaxLength=100,MinHeight=28,FocusVisualStyle=null};panel.Children.Add(restReminder);var save=new Button{Content="保存设置",HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,20,0,0),Background=Brush("#30FFFFFF")};save.Click+=(_,_)=>{string selected=zones.Text.Trim();if(DateTimeZoneProviders.Tzdb.GetZoneOrNull(selected)==null){MessageBox.Show("请选择有效的时区。");return;}if(string.IsNullOrWhiteSpace(firstReminder.Text)||string.IsNullOrWhiteSpace(restReminder.Text)){MessageBox.Show("提醒文字不能为空。");return;}prefs.ReminderText=firstReminder.Text.Trim();prefs.RestReminderText=restReminder.Text.Trim();prefs.Zone=selected;prefs.Monday=monday.IsChecked==true;prefs.Use12Hour=twelve.IsChecked==true;prefs.ShowSeconds=seconds.IsChecked==true;displayedToday=null;calendarMonth=default;UpdateClock();prefs.Startup=startup.IsChecked==true;try{SetStartup(prefs.Startup);Save();w.Close();}catch(Exception ex){MessageBox.Show("无法更新开机启动："+ex.Message);}};panel.Children.Add(save);var body=new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};var layout=new Grid();layout.RowDefinitions.Add(new RowDefinition{Height=new GridLength(58)});layout.RowDefinitions.Add(new RowDefinition());var header=new Grid{Background=Brushes.Transparent,Margin=new Thickness(24,8,16,0)};header.MouseLeftButtonDown+=(_,e)=>{if(e.LeftButton==MouseButtonState.Pressed)w.DragMove();};header.Children.Add(new TextBlock{Text="设置",FontSize=22,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center});var close=new Button{Width=34,Height=34,Padding=new Thickness(7),HorizontalAlignment=HorizontalAlignment.Right,ToolTip="关闭",Content=new System.Windows.Shapes.Path{Data=Geometry.Parse("M 5,5 L 19,19 M 19,5 L 5,19"),Stroke=Brush("#FAFAFA"),StrokeThickness=2,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,Stretch=Stretch.Uniform}};close.Click+=(_,_)=>w.Close();header.Children.Add(close);layout.Children.Add(header);Grid.SetRow(body,1);layout.Children.Add(body);w.Content=new Border{CornerRadius=new CornerRadius(16),Background=(Brush)FindResource("GlassTint"),BorderBrush=(Brush)FindResource("GlassRim"),BorderThickness=new Thickness(1),Child=layout};GlassBackdrop? settingsGlass=null;w.SourceInitialized+=(_,_)=>settingsGlass=MakeGlass(w);w.Closed+=(_,_)=>{settingsGlass?.Dispose();previewTimer.Stop();settingsOpen=false;calibrationStatus=null;lastInside=DateTime.Now;};w.Show();}
 void SetStartup(bool enabled){using var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run",true); if(enabled){var exe=Environment.ProcessPath; if(exe!=null)key?.SetValue("EdgeTime",$"\"{exe}\"");}else key?.DeleteValue("EdgeTime",false);}
 string ReminderMessage()=>stage==1&&prefs.Continuous?prefs.RestReminderText:prefs.ReminderText;
 void ShowReminder(){if(fullscreenHidden){pendingFullscreenReminder=true;return;}string message=ReminderMessage();if(reminderHook!=null){reminderHook(message);return;}System.Media.SystemSounds.Asterisk.Play();if(reminder!=null){if(reminderTextBlock!=null)reminderTextBlock.Text=message;reminder.Activate();return;}var w=new Window{Title="Edge Time",Width=390,MinHeight=205,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterScreen,WindowStyle=WindowStyle.None,AllowsTransparency=true,Background=Brushes.Transparent,Foreground=Brushes.White,Topmost=true,ShowInTaskbar=true};var p=new StackPanel{Margin=new Thickness(28)};reminderTextBlock=new TextBlock{Text=message,FontSize=25,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,10,0,24)};p.Children.Add(reminderTextBlock);var ok=new Button{Content="知道了",Width=100,HorizontalAlignment=HorizontalAlignment.Left,Background=Brush("#30FFFFFF")};ok.Click+=(_,_)=>w.Close();p.Children.Add(ok);w.Content=new Border{Background=Brush("#E6262626"),CornerRadius=new CornerRadius(18),Child=p};w.Closed+=(_,_)=>{reminder=null;reminderTextBlock=null;};reminder=w;w.Show();w.Activate();}
 void Quit(){SystemEvents.PowerModeChanged-=PowerModeChanged;tick.Stop();StopWatchingClicks();mainGlass?.Dispose();tray?.Dispose();tray=null;tab?.Close();System.Windows.Application.Current.Shutdown();}
}
