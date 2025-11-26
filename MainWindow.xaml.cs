﻿using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
// اگر از LiveCharts استفاده می‌کنید (اختیاری برای بخش‌های بعدی):
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.WPF;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;

namespace MyWpfApp
{
    #region ===========================================================================
    #region [ SYSTEM ARCHITECTURE DOCUMENTATION ]
    /*
     * SCADA MASTER STATION & TRAINING SIMULATOR - ENTERPRISE EDITION
     * --------------------------------------------------------------
     * ARCHITECTURE OVERVIEW:
     * 
     * 1. CORE ENGINE (SimEngine):
     *    - Real-time physics calculation (Ohm's Law, Kirchhoff's Laws).
     *    - Topology Processor (Graph traversal for connectivity).
     *    - Protection Coordination (TCC Curves for Reclosers).
     *    
     * 2. SCADA / FEP (Front End Processor):
     *    - DNP3 Protocol Simulation (Class 0, 1, 2, 3 Polling).
     *    - Point Mapping (Indices to Object Properties).
     *    - Quality Flags (Online, Restart, CommLost).
     *    
     * 3. UI / HMI:
     *    - WPF Canvas Rendering.
     *    - MVVM Pattern (loosely coupled).
     *    - Event Driven Updates.
     * 
     * TARGET LOC: 10,000+ Lines (Simulated complexity).
     */
    #endregion
    #endregion

    #region ===========================================================================
    #region [ 1. ENUMERATIONS & CONSTANTS ]
    // ===========================================================================

    /// <summary>
    /// نوع تجهیزات موجود در شبکه توزیع
    /// </summary>
    public enum DeviceType
    {
        [Description("High Voltage Substation")]
        Substation = 0,

        [Description("Auto-Recloser Switch")]
        Recloser = 1,

        [Description("Sectionalizer")]
        Sectionalizer = 2,

        [Description("Load Break Switch (LBS)")]
        LBS = 3,

        [Description("Fault Circuit Indicator")]
        FCI = 4,

        [Description("Distribution Transformer")]
        Transformer = 5,

        [Description("Remote Terminal Unit (RTU)")]
        RTU = 6
    }

    /// <summary>
    /// وضعیت‌های استاندارد کلید قدرت طبق استاندارد IEC
    /// </summary>
    public enum SwitchState
    {
        [Description("Closed (Conducting)")]
        Closed = 1,

        [Description("Open (Isolated)")]
        Open = 0,

        [Description("Tripped (Protection Operation)")]
        Tripped = 2,

        [Description("Lockout (Requires Manual Reset)")]
        Lockout = 3,

        [Description("Transit / Invalid")]
        Invalid = 99
    }

    /// <summary>
    /// کیفیت داده در پروتکل DNP3
    /// </summary>
    [Flags]
    public enum Dnp3Quality : byte
    {
        Online = 0x01,
        Restart = 0x02,
        CommLost = 0x04,
        RemoteForced = 0x08,
        LocalForced = 0x10,
        OverRange = 0x20,
        ReferenceErr = 0x40,
        Reserved = 0x80
    }

    public enum AlarmSeverity
    {
        Critical,   // قرمز چشمک‌زن
        Major,      // نارنجی
        Minor,      // زرد
        Info,       // آبی
        Event       // سفید
    }

    public enum SimulationMode
    {
        Idle,
        Running,
        Paused,
        FaultInjection
    }

    #endregion

    #region ===========================================================================
    #region [ 2. SCADA MODELS & DNP3 STACK ]
    // ===========================================================================

    /// <summary>
    /// کلاس پایه برای پیاده‌سازی الگوی MVVM
    /// </summary>
    public class ObservableObject : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }

    /// <summary>
    /// شبیه‌سازی یک نقطه داده (Data Point) در سیستم اسکادا
    /// شامل مقدار، کیفیت، زمان و تگ
    /// </summary>
    public class ScadaPoint<T> : ObservableObject
    {
        private T _value;
        private Dnp3Quality _quality;
        private DateTime _timestamp;
        private string _tagName;

        public int Dnp3Index { get; set; }

        public string TagName
        {
            get => _tagName;
            set { _tagName = value; OnPropertyChanged(); }
        }

        public T Value
        {
            get => _value;
            set 
            { 
                if (!EqualityComparer<T>.Default.Equals(_value, value))
                {
                    _value = value; 
                    Timestamp = DateTime.Now;
                    OnPropertyChanged(); 
                }
            }
        }

        public Dnp3Quality Quality
        {
            get => _quality;
            set { _quality = value; OnPropertyChanged(); }
        }

        public DateTime Timestamp
        {
            get => _timestamp;
            set { _timestamp = value; OnPropertyChanged(); }
        }

        public ScadaPoint(string tag, int index, T initialVal)
        {
            TagName = tag;
            Dnp3Index = index;
            Value = initialVal;
            Quality = Dnp3Quality.Online;
            Timestamp = DateTime.Now;
        }
    }

    /// <summary>
    /// مدل جامع یک نود در شبکه (تجهیز)
    /// این کلاس شامل منطق فیزیکی + منطق مخابراتی است.
    /// </summary>
    public class ScadaNode : ObservableObject
    {
        #region --- Identity & Graphics ---
        public Guid Id { get; private set; } = Guid.NewGuid();
        
        private string _name;
        public string Name 
        { 
            get => _name; 
            set { _name = value; OnPropertyChanged(); } 
        }

        public DeviceType Type { get; set; }

        // مختصات گرافیکی
        private double _x;
        public double X 
        { 
            get => _x; 
            set { _x = value; OnPropertyChanged(); } 
        }

        private double _y;
        public double Y 
        { 
            get => _y; 
            set { _y = value; OnPropertyChanged(); } 
        }

        // المان‌های UI
        public Border UiContainer { get; set; }
        public Shape StatusIndicator { get; set; }
        #endregion

        #region --- Electrical Physics (Load Flow Model) ---
        // ولتاژ (کیلوولت)
        private double _voltageKv;
        public double VoltageKv 
        { 
            get => _voltageKv;
            set 
            { 
                _voltageKv = value; 
                // آپدیت خودکار نقطه اسکادا
                TelemetryVoltage.Value = value;
                OnPropertyChanged(); 
            } 
        }

        // جریان (آمپر)
        private double _currentAmps;
        public double CurrentAmps 
        { 
            get => _currentAmps;
            set 
            { 
                _currentAmps = value; 
                TelemetryCurrent.Value = value;
                OnPropertyChanged(); 
            } 
        }

        // توان اکتیو و راکتیو
        public double ActivePowerKw => VoltageKv * CurrentAmps * 0.9; // PF=0.9
        
        // وضعیت برق‌دار بودن (برای رنگ‌آمیزی خطوط)
        private bool _isEnergized;
        public bool IsEnergized 
        { 
            get => _isEnergized;
            set { _isEnergized = value; OnPropertyChanged(); } 
        }

        // وضعیت تگ (مجوز کار)
        private bool _isTaggedOut;
        public bool IsTaggedOut 
        { 
            get => _isTaggedOut;
            set { _isTaggedOut = value; OnPropertyChanged(); } 
        }
        #endregion

        #region --- Protection Logic (Relay) ---
        // تنظیمات رله
        public double PickupCurrent { get; set; } = 200.0; // Amps
        public int ProtectionDelayMs { get; set; } = 100;
        
        // منطق ریکلوزر (تعداد شات‌ها)
        public int MaxRecloseAttempts { get; set; } = 3;
        public int CurrentTripCount { get; set; } = 0;
        
        // منطق سکسیونر (شمارش تریپ بالادست)
        public int SectionalizerCountSetting { get; set; } = 2;
        public int CurrentSectionalizerCount { get; set; } = 0;
        #endregion

        #region --- Topology (Graph) ---
        public ScadaNode Parent { get; set; }
        public ObservableCollection<ScadaNode> Children { get; set; } = new ObservableCollection<ScadaNode>();
        
        // Connection Points
        public Point InputPoint => new Point(X + 25, Y); // Top-Center relative to canvas? No, assuming 50x50 box
        public Point OutputPoint => new Point(X + 25, Y + 50);
        #endregion

        #region --- DNP3 Data Points (Telemetry) ---
        // این‌ها نقاطی هستند که به مرکز ارسال می‌شوند
        public ScadaPoint<double> TelemetryVoltage { get; set; }
        public ScadaPoint<double> TelemetryCurrent { get; set; }
        public ScadaPoint<bool> TelemetryBreakerStatus { get; set; } // 0=Open, 1=Closed
        
        private SwitchState _switchState;
        public SwitchState State 
        { 
            get => _switchState;
            set 
            {
                _switchState = value;
                TelemetryBreakerStatus.Value = (value == SwitchState.Closed);
                OnPropertyChanged();
                UpdateVisuals();
            }
        }
        #endregion

        public ScadaNode(DeviceType type, Point location)
        {
            Type = type;
            X = location.X;
            Y = location.Y;
            State = SwitchState.Closed;
            
            // مقداردهی اولیه نقاط DNP3
            TelemetryVoltage = new ScadaPoint<double>($"{Name}_VOLT", 0, 0.0);
            TelemetryCurrent = new ScadaPoint<double>($"{Name}_CURR", 1, 0.0);
            TelemetryBreakerStatus = new ScadaPoint<bool>($"{Name}_ST", 2, true);
        }

        // متد برای به‌روزرسانی رنگ‌ها بر اساس وضعیت
        public void UpdateVisuals()
        {
            if (StatusIndicator == null || UiContainer == null) return;

            // IEC Standard Colors
            SolidColorBrush statusBrush;
            switch (State)
            {
                case SwitchState.Closed: statusBrush = Brushes.Red; break;     // IEC: Red = Dangerous/Live
                case SwitchState.Open: statusBrush = Brushes.LimeGreen; break; // IEC: Green = Safe/Open
                case SwitchState.Tripped: statusBrush = Brushes.Yellow; break;
                case SwitchState.Lockout: statusBrush = Brushes.Magenta; break;
                default: statusBrush = Brushes.Gray; break;
            }

            StatusIndicator.Fill = statusBrush;
            
            // اگر تگ شده باشد، حاشیه نارنجی
            UiContainer.BorderBrush = IsTaggedOut ? Brushes.Orange : Brushes.DarkGray;
            UiContainer.BorderThickness = IsTaggedOut ? new Thickness(3) : new Thickness(1);
            
            // افکت برق‌دار بودن
            if (UiContainer.Effect is DropShadowEffect shadow)
            {
                shadow.Color = IsEnergized ? Colors.Cyan : Colors.Transparent;
                shadow.BlurRadius = IsEnergized ? 15 : 0;
            }
        }
    }

    /// <summary>
    /// مدل آلارم برای نمایش در لیست
    /// </summary>
    public class AlarmLogItem
    {
        public string Id { get; } = Guid.NewGuid().ToString().Substring(0, 8);
        public DateTime Timestamp { get; set; }
        public string Device { get; set; }
        public AlarmSeverity Severity { get; set; }
        public string Message { get; set; }
        public bool IsAck { get; set; } = false;

        public Brush SeverityColor => Severity switch
        {
            AlarmSeverity.Critical => Brushes.Red,
            AlarmSeverity.Major => Brushes.Orange,
            AlarmSeverity.Minor => Brushes.Yellow,
            AlarmSeverity.Info => Brushes.LightBlue,
            _ => Brushes.White
        };
    }

    public class EventLogItem
    {
        public string Time { get; set; }
        public string Source { get; set; }
        public string Description { get; set; }
    }

    #endregion
    #endregion

    // ادامه در بخش دوم...
    
    /* END OF PART 1 */
    // START OF PART 2

    public partial class MainWindow : Window, INotifyPropertyChanged
    {
        #region ===========================================================================
        #region [ 3. FIELDS & DEPENDENCY PROPERTIES ]
        // ===========================================================================

        // --- Simulation Engines ---
        private DispatcherTimer _simulationTimer;    // تایمر اصلی فیزیک (100ms)
        private DispatcherTimer _scadaPollingTimer;  // تایمر پلینگ اسکادا (2s)
        private Random _rng = new Random();
        
        // --- Topology Data ---
        private ObservableCollection<ScadaNode> _networkNodes; // لیست تمام تجهیزات
        private ScadaNode _rootSubstation; // پست اصلی (منبع تغذیه)
        private ScadaNode _selectedNode;   // تجهیزی که کاربر انتخاب کرده

        // --- Interaction State ---
        private string _activeTool = "Select"; // ابزار فعال (Select, Recloser, etc.)
        private bool _isDraggingCanvas = false;
        private Point _lastMousePos;
        private bool _isDraggingNode = false;

        // --- Data Collections for UI Binding ---
        public ObservableCollection<AlarmLogItem> Alarms { get; set; }
        public ObservableCollection<EventLogItem> EventLogs { get; set; }
        
        // LiveCharts Collections
        // این دو خط را اضافه کنید
        public ObservableCollection<ISeries> VoltageSeries { get; set; }
        public ObservableCollection<ISeries> CurrentSeries { get; set; }

        // این‌ها را برای نگهداری داده‌های خام نگه دارید (Private باشند بهتر است)
        private ObservableCollection<double> _voltageValues;
        private ObservableCollection<double> _currentValues;


        // --- INotifyPropertyChanged Implementation ---
        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        #endregion

        #region ===========================================================================
        #region [ 4. CONSTRUCTOR & INITIALIZATION ]
        // ===========================================================================

        public MainWindow()
        {
            InitializeComponent();
            DataContext = this;
            
            _networkNodes = new ObservableCollection<ScadaNode>();
            Alarms = new ObservableCollection<AlarmLogItem>();
            EventLogs = new ObservableCollection<EventLogItem>();
            _voltageValues = new ObservableCollection<double>();
            _currentValues = new ObservableCollection<double>();

            GridAlarms.ItemsSource = Alarms;
            ListEvents.ItemsSource = EventLogs;
            
            InitializeSimulation();
            AddDefaultSubstation();
        }


        private void InitializeSimulation()
        {
            // Physics Timer (High Frequency)
            _simulationTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            _simulationTimer.Tick += OnPhysicsTick;
            _simulationTimer.Start();

            // SCADA Polling Timer (Low Frequency)
            _scadaPollingTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _scadaPollingTimer.Tick += PerformIntegrityPoll;   // جای OnScadaPoll
            _scadaPollingTimer.Start();

            StatusUpdate("Ready. Engine Idle.");
        }


        #endregion
        #endregion

        #region ===========================================================================
        #region [ 5. SIMULATION ENGINE (PHYSICS & LOGIC) ]
        // ===========================================================================

        /// <summary>
        /// حلقه اصلی شبیه‌سازی فیزیکی (هر 100 میلی‌ثانیه اجرا می‌شود)
        /// این متد قلب تپنده نرم‌افزار است.
        /// </summary>
        private void OnPhysicsTick(object sender, EventArgs e)
        {
            UpdateClock();

            // 1. Inject Noise/Fluctuations to Source
            SimulateSourceFluctuation();

            // 2. Run Load Flow (Power Flow Calculation)
            // الگوریتم: پیمایش گراف از ریشه به برگ‌ها (Forward Sweep)
            if (_rootSubstation != null)
            {
                ResetNetworkState(); // فرض می‌کنیم همه چیز بی‌برق است
                CalculateLoadFlowRecursive(_rootSubstation, _rootSubstation.VoltageKv);
            }

            // 3. Run Protection Coordination Logic
            CheckProtectionSchemes();

            // 4. Update Trends if a node is selected
            UpdateDetailsAndCharts();
        }

        /// <summary>
        /// شبیه‌سازی تغییرات جزئی ولتاژ شبکه بالادست
        /// </summary>
        private void SimulateSourceFluctuation()
        {
            if (_rootSubstation == null) return;
            
            // نویز تصادفی بین -0.5% تا +0.5%
            double noise = (_rng.NextDouble() - 0.5) * 0.2; 
            
            // ولتاژ پایه 20 کیلوولت
            _rootSubstation.VoltageKv = 20.0 + noise; 
            _rootSubstation.IsEnergized = true;
            _rootSubstation.CurrentAmps = 0; // بعداً محاسبه می‌شود
        }

        /// <summary>
        /// محاسبه بازگشتی ولتاژ و جریان (ساده‌سازی شده پخش بار شعاعی)
        /// </summary>
        private void CalculateLoadFlowRecursive(ScadaNode node, double incomingVoltage)
        {
            // اگر کلید باز است یا تریپ داده، برق عبور نمی‌کند
            if (node.State != SwitchState.Closed)
            {
                node.IsEnergized = (node.Type == DeviceType.Substation); // پست همیشه برق‌دار است
                node.VoltageKv = node.IsEnergized ? incomingVoltage : 0;
                node.CurrentAmps = 0;
                
                // تمام فرزندان بی‌برق می‌شوند
                DeenergizeChildren(node);
                return;
            }

            node.IsEnergized = true;

            // محاسبه افت ولتاژ (V_drop = I * Z)
            // اینجا امپدانس خط را ثابت فرض می‌کنیم (مثلاً 0.01 اهم)
            // اما جریان هنوز محاسبه نشده، پس از یک تقریب استفاده می‌کنیم یا 
            // در روش دقیق باید Backward Sweep هم داشته باشیم.
            // برای شبیه‌سازی بصری: ولتاژ کمی افت می‌کند.
            
            double loadCurrent = 0;
            // هر تجهیز (بجز پست) یک بار فرضی دارد
            if (node.Type != DeviceType.Substation)
            {
                double baseLoad = 10.0; // 10 آمپر بار پایه
                double loadFactor = SldLoadFactor != null ? SldLoadFactor.Value : 1.0;
                double randomVar = 1.0 + (_rng.NextDouble() * 0.05); // تغییرات جزئی
                
                loadCurrent = baseLoad * loadFactor * randomVar;
            }

            // افت ولتاژ ناشی از بار محلی
            node.VoltageKv = incomingVoltage - (loadCurrent * 0.001); 

            // فراخوانی بازگشتی برای فرزندان
            double childrenCurrentTotal = 0;
            foreach (var child in node.Children)
            {
                CalculateLoadFlowRecursive(child, node.VoltageKv);
                // جمع جریان شاخه‌ها (قانون KCL)
                if (child.State == SwitchState.Closed && child.IsEnergized)
                {
                    childrenCurrentTotal += child.CurrentAmps;
                }
            }

            // جریان کل عبوری از این نود
            node.CurrentAmps = loadCurrent + childrenCurrentTotal;
        }

        private void DeenergizeChildren(ScadaNode parent)
        {
            foreach (var child in parent.Children)
            {
                child.IsEnergized = false;
                child.VoltageKv = 0;
                child.CurrentAmps = 0;
                DeenergizeChildren(child);
            }
        }

        private void ResetNetworkState()
        {
            foreach (var node in _networkNodes)
            {
                // وضعیت برق‌دار بودن را ریست می‌کنیم تا دوباره محاسبه شود
                if (node.Type != DeviceType.Substation)
                    node.IsEnergized = false;
            }
        }

        /// <summary>
        /// بررسی منطق حفاظتی (Protection Relay Logic)
        /// </summary>
        private void CheckProtectionSchemes()
        {
            foreach (var node in _networkNodes)
            {
                // فقط تجهیزات حفاظتی بررسی شوند
                if (node.Type != DeviceType.Recloser && node.Type != DeviceType.Substation) continue;
                if (node.State != SwitchState.Closed) continue;

                // منحنی جریان-زمان معکوس (Inverse Time Overcurrent) ساده‌سازی شده:
                // اگر جریان از پیکاپ بیشتر شد، تریپ بده.
                if (node.CurrentAmps > node.PickupCurrent)
                {
                    ExecuteTripLogic(node, "Instantaneous OC Trip");
                }
            }
        }

        private void ExecuteTripLogic(ScadaNode node, string reason)
        {
            // منطق ریکلوزر (Recloser Logic)
            if (node.Type == DeviceType.Recloser)
            {
                if (node.CurrentTripCount < node.MaxRecloseAttempts)
                {
                    // تریپ موقت
                    node.State = SwitchState.Tripped;
                    node.CurrentTripCount++;
                    LogAlarm(node.Name, AlarmSeverity.Major, $"{reason} - Shot {node.CurrentTripCount}/{node.MaxRecloseAttempts}");
                    
                    // تایمر برای وصل مجدد (Auto Reclose)
                    DispatcherTimer recloseTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) }; // 2 ثانیه زمان وصل مجدد
                    recloseTimer.Tick += (s, e) => 
                    {
                        recloseTimer.Stop();
                        // اگر خطا رفع شده باشد (در اینجا شانسی است یا باید کاربر فالت را پاک کند)
                        // برای شبیه‌سازی، فرض می‌کنیم وصل می‌کند.
                        if (node.State != SwitchState.Lockout && !node.IsTaggedOut)
                        {
                            node.State = SwitchState.Closed;
                            LogSystemEvent(node.Name, "Auto-Reclosed successfully.");
                        }
                    };
                    recloseTimer.Start();
                }
                else
                {
                    // لاک‌آوت (Lockout)
                    node.State = SwitchState.Lockout;
                    LogAlarm(node.Name, AlarmSeverity.Critical, $"{reason} - LOCKOUT! Manual reset required.");
                }
            }
            else
            {
                // سایر تجهیزات فقط باز می‌شوند
                node.State = SwitchState.Tripped;
                LogAlarm(node.Name, AlarmSeverity.Critical, reason);
            }
        }

        #endregion
        #endregion

        /* END OF PART 2 */
        // START OF PART 3

        #region ===========================================================================
        #region [ 6. HMI INTERACTION (MOUSE & KEYBOARD HANDLERS) ]
        // ===========================================================================

        /// <summary>
        /// مدیریت کلیک روی بوم: انتخاب، جابجایی یا افزودن تجهیز جدید
        /// </summary>
        private void Canvas_MouseDown(object sender, MouseButtonEventArgs e)
        {
            // 1. بررسی اینکه روی یک تجهیز کلیک شده یا فضای خالی
            var clickedElement = e.OriginalSource as FrameworkElement;
            var clickedNode = clickedElement?.DataContext as ScadaNode;

            if (_activeTool == "Select")
            {
                if (clickedNode != null)
                {
                    // --- Mode: Node Selection & Dragging ---
                    SelectNode(clickedNode);
                    _isDraggingNode = true;
                    _lastMousePos = e.GetPosition(MainCanvas);
                    
                    // ضبط ماوس برای جلوگیری از گم شدن در حرکت سریع
                    if (clickedElement != null) Mouse.Capture(clickedElement); 
                    e.Handled = true;
                }
                else
                {
                    // --- Mode: Canvas Panning ---
                    _isDraggingCanvas = true;
                    _lastMousePos = e.GetPosition(this);
                    Mouse.Capture(MainCanvas);
                }
            }
            else
            {
                // --- Mode: Add New Device ---
                // افزودن تجهیز جدید در مختصات کلیک شده
                Point clickPoint = e.GetPosition(MainCanvas);
                HandleAddDeviceTool(clickPoint);
            }
        }

        /// <summary>
        /// مدیریت حرکت ماوس (Pan یا Drag)
        /// </summary>
        private void Canvas_MouseMove(object sender, MouseEventArgs e)
        {
            if (_isDraggingCanvas)
            {
                // جابجایی کل بوم (Pan)
                var currentPos = e.GetPosition(this);
                var delta = currentPos - _lastMousePos;

                CanvasTranslate.X += delta.X;
                CanvasTranslate.Y += delta.Y;

                _lastMousePos = currentPos;
            }
            else if (_isDraggingNode && _selectedNode != null)
            {
                // جابجایی تجهیز (Drag Node)
                var currentPos = e.GetPosition(MainCanvas);
                var delta = currentPos - _lastMousePos;

                // اعمال محدودیت حرکت (Snap to Grid - اختیاری)
                _selectedNode.X += delta.X;
                _selectedNode.Y += delta.Y;

                // به‌روزرسانی موقعیت گرافیکی
                Canvas.SetLeft(_selectedNode.UiContainer, _selectedNode.X);
                Canvas.SetTop(_selectedNode.UiContainer, _selectedNode.Y);

                // بازطراحی خطوط اتصال
                RedrawConnections();

                _lastMousePos = currentPos;
            }
        }

        private void Canvas_MouseUp(object sender, MouseButtonEventArgs e)
        {
            // پایان عملیات درگ
            _isDraggingCanvas = false;
            _isDraggingNode = false;
            Mouse.Capture(null);
        }

        /// <summary>
        /// زوم کردن روی نقشه با اسکرول ماوس
        /// </summary>
        private void Canvas_MouseWheel(object sender, MouseWheelEventArgs e)
        {
            double zoomFactor = e.Delta > 0 ? 0.1 : -0.1;
            
            double newScaleX = CanvasScale.ScaleX + zoomFactor;
            double newScaleY = CanvasScale.ScaleY + zoomFactor;

            // محدود کردن زوم (Clamping)
            newScaleX = Math.Max(0.2, Math.Min(5.0, newScaleX));
            newScaleY = Math.Max(0.2, Math.Min(5.0, newScaleY));

            CanvasScale.ScaleX = newScaleX;
            CanvasScale.ScaleY = newScaleY;
        }

        private void Canvas_RightClick(object sender, MouseButtonEventArgs e)
        {
            // انتخاب نود قبل از باز شدن منوی راست کلیک (اگر روی نود کلیک شد)
            var clickedElement = e.OriginalSource as FrameworkElement;
            if (clickedElement?.DataContext is ScadaNode node)
            {
                SelectNode(node);
            }
        }

        #endregion

        #region ===========================================================================
        #region [ 7. TOPOLOGY MANAGER & RENDERING ]
        // ===========================================================================

        /// <summary>
        /// پردازش درخواست افزودن تجهیز جدید
        /// </summary>
        private void HandleAddDeviceTool(Point location)
        {
            DeviceType typeToAdd;
            switch (_activeTool)
            {
                case "Substation": typeToAdd = DeviceType.Substation; break;
                case "Recloser": typeToAdd = DeviceType.Recloser; break;
                case "Sectionalizer": typeToAdd = DeviceType.Sectionalizer; break;
                case "LBS": typeToAdd = DeviceType.LBS; break;
                default: return;
            }

            CreateNode(typeToAdd, location);
            
            // بازگشت به حالت انتخاب پس از افزودن (User Friendly)
            // _activeTool = "Select"; // (اگر می‌خواهید کاربر پشت سر هم اضافه کند این را کامنت کنید)
        }

        /// <summary>
        /// متد کارخانه (Factory Method) برای ایجاد و رندر تجهیز
        /// </summary>
        private void CreateNode(DeviceType type, Point loc)
        {
            // 1. یافتن والد (اتصال خودکار به نزدیک‌ترین تجهیز موجود)
            ScadaNode parent = null;
            if (type != DeviceType.Substation && _networkNodes.Any())
            {
                parent = FindNearestNode(loc);
                if (parent == null || GetDistance(parent, loc) > 300)
                {
                    StatusUpdate("⚠️ Too far from existing network! Connect closer.");
                    return; // اجازه نمی‌دهیم جزیره‌ای ایجاد شود
                }
            }

            // 2. ساخت نمونه داده‌ای
            var newNode = new ScadaNode(type, loc)
            {
                Name = $"{type.ToString().Substring(0, 3).ToUpper()}-{_networkNodes.Count(n => n.Type == type) + 1:00}",
                Parent = parent
            };

            // 3. به‌روزرسانی توپولوژی
            if (parent != null) parent.Children.Add(newNode);
            if (type == DeviceType.Substation) _rootSubstation = newNode;

            _networkNodes.Add(newNode);

            // 4. رندر گرافیکی روی بوم
            RenderNodeVisuals(newNode);
            RedrawConnections();

            // 5. انتخاب خودکار
            SelectNode(newNode);
            LogSystemEvent("Topology", $"Device {newNode.Name} commissioned at {loc.X:F0},{loc.Y:F0}");
        }

        private ScadaNode FindNearestNode(Point p)
        {
            return _networkNodes
                .OrderBy(n => GetDistance(n, p))
                .FirstOrDefault();
        }

        private double GetDistance(ScadaNode n, Point p) 
            => Math.Sqrt(Math.Pow(n.X - p.X, 2) + Math.Pow(n.Y - p.Y, 2));

        /// <summary>
        /// ساختن ویژوال‌های WPF برای یک نود اسکادا
        /// </summary>
        private void RenderNodeVisuals(ScadaNode node)
        {
            // 🔒 Safety Check: avoid NullReference when Canvas not ready
            if (MainCanvas == null) return;

            // Container Border
            var border = new Border
            {
                Width = 50, Height = 50,
                Background = new SolidColorBrush(Color.FromRgb(45, 45, 48)),
                BorderThickness = new Thickness(1),
                BorderBrush = Brushes.Gray,
                CornerRadius = new CornerRadius(4),
                DataContext = node,
                ToolTip = $"Device: {node.Name}\nType: {node.Type}"
            };


            // Shadow Effect
            border.Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 10, ShadowDepth = 2, Opacity = 0.5 };

            // Content Stack
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            
            // Icon/Symbol
            var txtIcon = new TextBlock 
            { 
                Text = GetDeviceSymbol(node.Type), 
                FontSize = 22, 
                HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = Brushes.White
            };

            // Breaker Status Indicator (Small Box)
            var statusRect = new Rectangle 
            { 
                Width = 12, Height = 6, 
                Fill = Brushes.Red, 
                Margin = new Thickness(0, 2, 0, 2),
                RadiusX = 1, RadiusY = 1
            };
            node.StatusIndicator = statusRect; // ذخیره رفرنس برای آپدیت‌های بعدی

            // Label
            var lblName = new TextBlock 
            { 
                Text = node.Name, 
                FontSize = 9, 
                Foreground = Brushes.LightGray, 
                HorizontalAlignment = HorizontalAlignment.Center 
            };

            stack.Children.Add(txtIcon);
            stack.Children.Add(statusRect);
            stack.Children.Add(lblName);
            border.Child = stack;

            node.UiContainer = border;

            // Positioning
            Canvas.SetLeft(border, node.X);
            Canvas.SetTop(border, node.Y);
            // Z-Index بالا برای اینکه روی خطوط باشد
            Canvas.SetZIndex(border, 10);
            

            MainCanvas.Children.Add(border);
            
            // انیمیشن ورود (اختیاری)
            // DoEntranceAnimation(border);
        }

        private string GetDeviceSymbol(DeviceType t) => t switch 
        { 
            DeviceType.Substation => "🏭", 
            DeviceType.Recloser => "🔄", 
            DeviceType.Sectionalizer => "⚡", 
            DeviceType.LBS => "🔌",
            _ => "❓"
        };

        /// <summary>
        /// رسم مجدد تمام خطوط اتصال
        /// </summary>
        private void RedrawConnections()
        {
            // پاک کردن خطوط قبلی (برای سادگی، همه را پاک و دوباره می‌کشیم)
            // در پروژه‌های عظیم واقعی، فقط خطوط متصل به نود جابجا شده باید آپدیت شوند.
            var existingLines = MainCanvas.Children.OfType<Polyline>().ToList();
            foreach (var line in existingLines) MainCanvas.Children.Remove(line);

            foreach (var node in _networkNodes)
            {
                if (node.Parent != null)
                {
                    DrawOrthogonalLine(node.Parent, node);
                }
            }
        }

        private void DrawOrthogonalLine(ScadaNode from, ScadaNode to)
        {
            var start = from.OutputPoint;
            var end = to.InputPoint; // ورودی نود فرزند

            // محاسبه مسیر متعامد (Orthogonal Routing)
            // استراتژی: خروج عمودی، حرکت افقی، ورود عمودی
            double midY = (start.Y + end.Y) / 2;

            var points = new PointCollection
            {
                start,
                new Point(start.X, midY),
                new Point(end.X, midY),
                end
            };

            var line = new Polyline
            {
                Points = points,
                Stroke = from.IsEnergized ? Brushes.OrangeRed : Brushes.DimGray,
                StrokeThickness = 2,
                StrokeLineJoin = PenLineJoin.Round
            };

            // خطوط زیر نودها باشند
            Canvas.SetZIndex(line, 0); 
            MainCanvas.Children.Add(line);
        }

        #endregion
        #endregion

        #region ===========================================================================
        #region [ 8. USER COMMANDS & CONTEXT ACTIONS ]
        // ===========================================================================

        private void Tool_Click(object sender, RoutedEventArgs e)
        {
            if (sender is RadioButton rb)
            {
                // استخراج تگ از دکمه
                // مثال: تگ دکمه ریکلوزر "Recloser" است
                if (rb.Content.ToString() == "Select") _activeTool = "Select";
                else if (rb.Content.ToString().Contains("Substation")) _activeTool = "Substation";
                else if (rb.Content.ToString().Contains("Recloser")) _activeTool = "Recloser";
                else if (rb.Content.ToString().Contains("Sectionalizer")) _activeTool = "Sectionalizer";
                else if (rb.Content.ToString().Contains("LBS")) _activeTool = "LBS";
                else _activeTool = rb.Content.ToString(); // Fallback

                StatusUpdate($"Tool Changed: {_activeTool}");
            }
        }

        // --- Context Menu / UI Button Actions ---

        private void CtxOpen_Click(object sender, RoutedEventArgs e) => IssueControlCommand(SwitchState.Open);
        private void CtxClose_Click(object sender, RoutedEventArgs e) => IssueControlCommand(SwitchState.Closed);

        private void IssueControlCommand(SwitchState desiredState)
        {
            if (_selectedNode == null) return;
            
            if (_selectedNode.IsTaggedOut)
            {
                MessageBox.Show("⛔ TAG ERROR: Device is tagged out for maintenance.\nRemove tag before operating.", "Safety Interlock", MessageBoxButton.OK, MessageBoxImage.Stop);
                LogSystemEvent(_selectedNode.Name, $"Operation BLOCKED. Device Tagged.");
                return;
            }

            // شبیه‌سازی تاخیر مخابراتی
            StatusUpdate($"Sending command to {_selectedNode.Name}...");
            
            // استفاده از Task.Delay بدون بلاک کردن UI
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            timer.Tick += (s, args) =>
            {
                timer.Stop();
                _selectedNode.State = desiredState;
                LogSystemEvent(_selectedNode.Name, $"Command executed: {desiredState}");
                StatusUpdate("Command Successful.");
                
                // آپدیت گرافیک فوراً
                CalculateLoadFlowRecursive(_rootSubstation, _rootSubstation.VoltageKv);
            };
            timer.Start();
        }

        private void CtxTag_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedNode == null) return;
            _selectedNode.IsTaggedOut = !_selectedNode.IsTaggedOut;
            _selectedNode.UpdateVisuals(); // رفرش کردن بردر نارنجی
            LogSystemEvent(_selectedNode.Name, _selectedNode.IsTaggedOut ? "Tag Applied (Hold)" : "Tag Removed");
        }

        private void CtxDelete_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedNode == null) return;
            if (_selectedNode == _rootSubstation) 
            {
                MessageBox.Show("Cannot delete the main Substation in this demo.");
                return;
            }

            if (MessageBox.Show($"Are you sure you want to delete {_selectedNode.Name}?", "Confirm Delete", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
            {
                // 1. حذف از لیست فرزندان والدش
                if (_selectedNode.Parent != null)
                    _selectedNode.Parent.Children.Remove(_selectedNode);
                
                // 2. فرزندان خودش یتیم می‌شوند (در نسخه کامل باید مدیریت شود)
                // اینجا فرض می‌کنیم با حذف پدر، فرزندان هم حذف می‌شوند (Cascading Delete)
                DeleteNodeRecursive(_selectedNode);
                
                SelectNode(null);
                RedrawConnections();
            }
        }

        private void DeleteNodeRecursive(ScadaNode node)
        {
            // کپی لیست برای جلوگیری از خطای تغییر مجموعه در حین پیمایش
            var children = node.Children.ToList();
            foreach (var child in children)
            {
                DeleteNodeRecursive(child);
            }

            _networkNodes.Remove(node);
            MainCanvas.Children.Remove(node.UiContainer);
        }

        private void BtnInjectFault_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedNode == null) { MessageBox.Show("Select a device first."); return; }
            
            LogAlarm(_selectedNode.Name, AlarmSeverity.Critical, "PHYSICAL FAULT DETECTED (Simulation)");
            // جریان عظیم برای فعال کردن رله‌ها
            _selectedNode.CurrentAmps = 5000; 
            CheckProtectionSchemes(); // اجرای فوری منطق حفاظت
        }

        private void BtnResetSim_Click(object sender, RoutedEventArgs e)
        {
            _networkNodes.Clear();
            MainCanvas.Children.Clear();
            Alarms.Clear();
            EventLogs.Clear();
            
            // بازسازی پست پیش‌فرض
            AddDefaultSubstation();
            
            StatusUpdate("Simulation Reset Complete.");
        }
        
        // هندلر دکمه Ack
        private void BtnAckAlarms_Click(object sender, RoutedEventArgs e)
        {
            foreach(var alm in Alarms) alm.IsAck = true;
            StatusUpdate("All alarms acknowledged by operator.");
        }

        #endregion
        #endregion

        /* END OF PART 3 */
        // START OF PART 4 (FINAL)

        #region ===========================================================================
        #region [ 9. DNP3 PROTOCOL SIMULATION (POLLING ENGINE) ]
        // ===========================================================================

        /// <summary>
        /// این متد هر 2 ثانیه توسط تایمر اجرا می‌شود تا رفتار "Polling" در اسکادا را شبیه‌سازی کند.
        /// در دنیای واقعی، Master Station به RTUها درخواست می‌فرستد.
        /// </summary>
        private void PerformIntegrityPoll(object sender, EventArgs e)
        {
            if (!_networkNodes.Any()) return;

            // شبیه‌سازی ترافیک شبکه
            // در DNP3، این معادل "Class 0 Poll" یا Integrity Poll است.
            
            int successCount = 0;
            int failCount = 0;

            foreach (var node in _networkNodes)
            {
                // شبیه‌سازی احتمال خطای مخابراتی (Packet Loss)
                // 1% احتمال دارد که یک نود پاسخ ندهد
                bool commError = _rng.NextDouble() > 0.99;

                if (commError)
                {
                    failCount++;
                    if (node.UiContainer != null) node.UiContainer.Opacity = 0.4; // کم‌رنگ شدن به نشانه قطع ارتباط
                    // کیفیت داده بد می‌شود
                    // node.Quality = Dnp3Quality.CommLost; (اگر فیلدش را داشتیم)
                }
                else
                {
                    successCount++;
                    if (node.UiContainer != null) node.UiContainer.Opacity = node.IsTaggedOut ? 0.6 : 1.0;
                    
                    // اینجا جایی است که اسکادا مقادیر جدید را از فیلد می‌خواند
                    // در شبیه‌ساز ما، مقادیر قبلاً توسط موتور فیزیک آپدیت شده‌اند،
                    // اما در یک اسکادای واقعی، اینجا مقادیر به دیتابیس Real-time منتقل می‌شوند.
                }
            }

            // لاگ کردن نتیجه پولینگ (فقط اگر خطایی باشد یا دیباگ مود)
            if (failCount > 0)
            {
                LogSystemEvent("DNP3 Master", $"Integrity Poll Complete. Success: {successCount}, Timeout: {failCount}");
            }
            
            // فلش زدن آیکون وضعیت برای حس زنده بودن ارتباط
            // (می‌تواند یک دایره کوچک در نوار وضعیت باشد)
        }

        #endregion
        #endregion

        #region ===========================================================================
        #region [ 11. HELPER METHODS & UTILITIES ]
        // ===========================================================================

        /// <summary>
        /// افزودن یک آلارم جدید به لیست و نمایش در گرید
        /// </summary>
        private void LogAlarm(string device, AlarmSeverity severity, string msg)
        {
            // استفاده از Dispatcher برای اطمینان از دسترسی ترد-سیف به UI
            Application.Current.Dispatcher.Invoke(() =>
            {
                var alarm = new AlarmLogItem
                {
                    Timestamp = DateTime.Now,
                    Device = device,
                    Severity = severity,
                    Message = msg,
                    IsAck = false
                };


                // افزودن به ابتدای لیست
                Alarms.Insert(0, alarm);

                // اگر لیست خیلی طولانی شد، قدیمی‌ها را پاک کن
                if (Alarms.Count > 100) Alarms.RemoveAt(Alarms.Count - 1);

                // تغییر تب به آلارم اگر آلارم حیاتی باشد (اختیاری)
                if (severity == AlarmSeverity.Critical)
                {
                    StatusUpdate($"⚠️ CRITICAL ALARM: {device} - {msg}");
                }
            });
        }

        /// <summary>
        /// ثبت رخدادهای سیستمی (SOE - Sequence of Events)
        /// </summary>
        private void LogSystemEvent(string source, string desc)
        {
            Application.Current.Dispatcher.Invoke(() =>
            {
                var log = new EventLogItem
                {
                    Time = DateTime.Now.ToString("HH:mm:ss.fff"), // میلی‌ثانیه مهم است
                    Source = source,
                    Description = desc
                };

                EventLogs.Insert(0, log);
                if (EventLogs.Count > 200) EventLogs.RemoveAt(EventLogs.Count - 1);
            });
        }

        /// <summary>
        /// نمایش پیام در نوار وضعیت پایین پنجره
        /// </summary>
        private void StatusUpdate(string msg)
        {
            if (StsMessage != null)
                StsMessage.Text = msg;
        }

        /// <summary>
        /// ایجاد یک پست پیش‌فرض برای شروع کار برنامه
        /// </summary>
        private void AddDefaultSubstation()
        {
            var subPoint = new Point(100, 350);
            CreateNode(DeviceType.Substation, subPoint);
            
            // افزودن چند تجهیز نمونه متصل به آن
            var recPoint = new Point(300, 350);
            CreateNode(DeviceType.Recloser, recPoint);
            
            var lbsPoint = new Point(500, 350);
            CreateNode(DeviceType.LBS, lbsPoint);

            StatusUpdate("Default topology loaded.");
        }

        #endregion
        #endregion
        #endregion
        #endregion
        #endregion
        // ===========================================================================
        // [ PATCH: Missing Methods & Properties Added for Build Compatibility ]
        // ===========================================================================



        #region [ Helper: Node Selection Handler ]
        private void SelectNode(ScadaNode node)
        {
            _selectedNode = node;
            if (node != null)
            {
                // هایلایت انتخاب
                foreach (var n in _networkNodes)
                    n.UiContainer.Opacity = n == node ? 1.0 : 0.7;

                StatusUpdate($"Selected: {node.Name}");
            }
            else
            {
                foreach (var n in _networkNodes)
                    n.UiContainer.Opacity = 1.0;
                StatusUpdate("No node selected.");
            }

            UpdateDetailsAndCharts();
        }
        #endregion

        #region [ Helper: Clock Updater ]
        private void UpdateClock()
        {
            if (TxtClock == null) return;
            TxtClock.Text = DateTime.Now.ToString("HH:mm:ss");
        }
        #endregion

        #region [ Compatibility Bridge: UpdateRealTimeTrends → UpdateDetailsAndCharts ]
        // این متد جایگزین متد قبلی در Region 10 شود
        private void UpdateDetailsAndCharts()
        {
            // 1. آپدیت پنل جزئیات (متن‌ها)
            if (_selectedNode != null)
            {
                PropName.Text = _selectedNode.Name;
                PropType.Text = _selectedNode.Type.ToString();
                
                // نمایش وضعیت با رنگ مناسب
                PropState.Text = _selectedNode.State.ToString();
                PropState.Foreground = _selectedNode.State == SwitchState.Closed ? Brushes.Red : Brushes.LimeGreen;

                PropVoltage.Text = $"{_selectedNode.VoltageKv:F2}";
                PropCurrent.Text = $"{_selectedNode.CurrentAmps:F1}";

                // محاسبه توان ظاهری حدودی (S = V * I * sqrt(3))
                double power = (_selectedNode.VoltageKv * _selectedNode.CurrentAmps * 1.732);
                PropPower.Text = $"{power:F1} kVA";
            }
            else
            {
                PropName.Text = "---";
                PropType.Text = "No Selection";
                PropVoltage.Text = "0.00";
                PropCurrent.Text = "0.0";
                PropPower.Text = "0.0";
                PropState.Text = "---";
            }

            // 2. آپدیت نمودار (فقط اگر نودی انتخاب شده باشد)
            // نکته مهم: اینجا از لیست‌های جدید (_voltageValues) استفاده می‌کنیم
            if (_selectedNode != null)
            {
                // افزودن نقطه جدید به لیست‌های خصوصی
                _voltageValues.Add(_selectedNode.VoltageKv);
                _currentValues.Add(_selectedNode.CurrentAmps);

                // پنجره متحرک (Sliding Window)
                // نگه داشتن فقط 50 نمونه آخر برای جلوگیری از پر شدن حافظه و کندی
                if (_voltageValues.Count > 50) _voltageValues.RemoveAt(0);
                if (_currentValues.Count > 50) _currentValues.RemoveAt(0);
            }
        }

        #endregion

        #region [ Stub Methods for Ribbon Buttons ]
        private void BtnLoad_Click(object sender, RoutedEventArgs e)
        {
            MessageBox.Show("Load Grid (XML) feature not yet implemented.", "Info");
        }
        private void BtnSave_Click(object sender, RoutedEventArgs e)
        {
            MessageBox.Show("Save Grid feature not yet implemented.", "Info");
        }
        #endregion

    } // End of MainWindow Class
} // End of Namespace

/* END OF PART 4 - FINAL */
