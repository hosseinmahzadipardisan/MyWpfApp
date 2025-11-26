using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace MyWpfApp.Helpers
{
    /// <summary>
    /// کنترل ویژه زوم و پن — با محدودیت‌های ایمن برای نقشه‌های بزرگ (مثلاً SLD شبکه برق)
    /// نگه‌دارنده مرکزی بوم (Canvas) با قابلیت زوم نرم، مرزدار، و پن (Drag) پایدار
    /// </summary>
    public class ZoomBorder : Border
    {
        private UIElement _child;
        private Point _origin;
        private Point _start;

        private const double ZoomStep = 0.15;     // میزان افزایش یا کاهش زوم
        private const double ZoomMin = 0.4;       // کمترین میزان زوم
        private const double ZoomMax = 4.0;       // بیشترین میزان زوم

        // --- مدیریت ترنسفورم‌ها ---
        private TranslateTransform Translate => (TranslateTransform)((TransformGroup)_child.RenderTransform).Children[1];
        private ScaleTransform Scale => (ScaleTransform)((TransformGroup)_child.RenderTransform).Children[0];

        public override UIElement Child
        {
            get => base.Child;
            set
            {
                if (value != null && value != _child)
                    Initialize(value);
                base.Child = value;
            }
        }

        private void Initialize(UIElement element)
        {
            _child = element;

            var group = new TransformGroup();
            group.Children.Add(new ScaleTransform(1.0, 1.0));
            group.Children.Add(new TranslateTransform(0.0, 0.0));

            _child.RenderTransform = group;
            _child.RenderTransformOrigin = new Point(0, 0);

            MouseWheel += OnMouseWheel;
            MouseLeftButtonDown += OnMouseLeftButtonDown;
            MouseLeftButtonUp += OnMouseLeftButtonUp;
            MouseMove += OnMouseMove;
            PreviewMouseRightButtonDown += OnRightClickReset;
        }

        // --- رویداد زوم با چرخ ماوس ---
        private void OnMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (_child == null) return;

            double zoomDelta = e.Delta > 0 ? ZoomStep : -ZoomStep;
            double newScale = Math.Clamp(Scale.ScaleX + zoomDelta, ZoomMin, ZoomMax);
            zoomDelta = newScale - Scale.ScaleX; // اصلاح دامنه واقعی

            Point relative = e.GetPosition(_child);
            double absX = relative.X * Scale.ScaleX + Translate.X;
            double absY = relative.Y * Scale.ScaleY + Translate.Y;

            Scale.ScaleX += zoomDelta;
            Scale.ScaleY += zoomDelta;

            // حفظ موقعیت نقطه‌ی تحت اشاره‌ی ماوس
            Translate.X = absX - relative.X * Scale.ScaleX;
            Translate.Y = absY - relative.Y * Scale.ScaleY;
        }

        // --- شروع درگ برای پن ---
        private void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (_child == null) return;

            _start = e.GetPosition(this);
            _origin = new Point(Translate.X, Translate.Y);
            Cursor = Cursors.Hand;
            _child.CaptureMouse();
        }

        // --- پایان درگ ---
        private void OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (_child == null) return;

            _child.ReleaseMouseCapture();
            Cursor = Cursors.Arrow;
        }

        // --- در حال درگ ---
        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            if (_child == null || !_child.IsMouseCaptured) return;

            Vector delta = _start - e.GetPosition(this);
            Translate.X = _origin.X - delta.X;
            Translate.Y = _origin.Y - delta.Y;
        }

        // --- راست‌کلیک برای ریست کامل نقشه ---
        private void OnRightClickReset(object sender, MouseButtonEventArgs e)
        {
            if (_child == null) return;

            Scale.ScaleX = Scale.ScaleY = 1.0;
            Translate.X = Translate.Y = 0.0;
        }

        /// <summary>
        /// متدی عمومی برای تنظیم زوم از کد دیگر (مثلاً دکمه زوم‌این / زوم‌اوت)
        /// </summary>
        public void SetZoom(double factor, Point? center = null)
        {
            if (_child == null) return;
            Point relative = center ?? new Point(_child.RenderSize.Width / 2, _child.RenderSize.Height / 2);
            double absX = relative.X * Scale.ScaleX + Translate.X;
            double absY = relative.Y * Scale.ScaleY + Translate.Y;

            Scale.ScaleX = Scale.ScaleY = Math.Clamp(factor, ZoomMin, ZoomMax);
            Translate.X = absX - relative.X * Scale.ScaleX;
            Translate.Y = absY - relative.Y * Scale.ScaleY;
        }
    }
}
