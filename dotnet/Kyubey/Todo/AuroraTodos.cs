using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Kyubey.Fx;
using Kyubey.Fx.Styling;

namespace Kyubey.Todo;

/// <summary>
/// 오로라(빛 속 입력창)에 띄우는 오늘 할 일 (Java 판 AuroraTodos 그대로). 할 일마다 카테고리 색 테두리 풍선.
///  - 안 한 건 입력창 밑 빛에서 벽에 튕기며 돌아다닌다. 끝내면 로켓처럼 쏘아 올린다 — 잠깐 멈추고 둘레에
///    카테고리 색 타원 빛이 피어오른 뒤, 가속하다 같은 빠르기로 입력창 위 빛까지 비스듬히 올라가고 감속해 멈춘다.
///    체크를 풀면 입력창 밑 아무 데로나 순간이동한다
///  - 늘 느리게 다니고 마우스가 가까울수록 더 느려진다. 밀린 할 일은 밀린 날수만큼 조금씩 빨리
///  - 풍선을 잡아 끌어 제 칸 안 아무 데나 놓는다. 체크칸을 누르면 기본 위젯에서 누른 것과 같다
/// </summary>
public sealed class AuroraTodos : Canvas
{
    private const double BaseSpeed = 30;
    private const double SlowRadius = 260;
    private const double MinFactor = 0.08;
    private const double OverdueStep = 0.4;
    private const int OverdueCap = 5;
    private const double LaunchPause = 0.55;
    private const double LaunchAccel = 110;
    private const double LaunchDecel = 90;
    private const double LaunchSpeed = 140;
    private const double LaunchCrawl = 4;
    private const double TrailWide = 1.5;
    private const double TrailLong = 2.6;
    private const double TrailPerSpeed = 0.22;
    private const double InputGap = 14;
    private const double EdgeX = 70;
    private const double EdgeY = 36;
    private const double GlowRadius = 0.42;
    private const double TextMax = 200;

    private enum State { Wander, Launch }

    private sealed class Bubble
    {
        private readonly AuroraTodos owner;
        public TodoStore.Todo Todo;
        public readonly FxHBox Node;
        public readonly TodoPane.Clover Clover;
        public readonly FxLabel Text = new("", "todo-text") { MaxWidth = TextMax };
        public double X, Y, Dx, Dy;
        public bool Placed, Dragging, Done;
        public double GrabX, GrabY;
        public double Factor = 1;
        public State State = State.Wander;
        public double LaunchTime, Speed, FromX, FromY, LaunchDx, LaunchDy, LaunchLength, Launched;
        public Border? Flame;

        public Bubble(AuroraTodos owner, TodoStore.Todo todo)
        {
            this.owner = owner;
            Todo = todo;
            Done = IsDone(todo);
            Clover = new TodoPane.Clover(TodoPane.ColorOf(owner.pane.ColorOf(todo)), Done);
            Node = Css.Add(new FxHBox(8, Clover, Text) { Alignment = Pos.CenterLeft }, "aurora-todo");
            WindowDrag.SetNoDrag(Node, true);
            Node.Cursor = Cursors.Hand;
            Aim();
            Clover.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                owner.pane.Toggle(Todo);
            };
            Node.MouseLeftButtonDown += (_, e) =>
            {
                if (Visuals.Within(e.OriginalSource as DependencyObject, Clover))
                    return;
                e.Handled = true;
                var at = e.GetPosition(owner);
                Dragging = true;
                GrabX = at.X - X;
                GrabY = at.Y - Y;
                Node.Cursor = Cursors.SizeAll;
                Node.CaptureMouse();
                Panel.SetZIndex(Node, ++owner.topZ);
            };
            Node.MouseMove += (_, e) =>
            {
                if (!Dragging)
                    return;
                e.Handled = true;
                var at = e.GetPosition(owner);
                var band = owner.Band(Done);
                X = Clamp(at.X - GrabX, band[0], band[1] - Width);
                Y = Clamp(at.Y - GrabY, band[2], band[3] - Height);
                owner.KeepInGlow(this, false);
                Land();
                Place();
            };
            Node.MouseLeftButtonUp += (_, e) =>
            {
                if (!Dragging)
                    return;
                e.Handled = true;
                Dragging = false;
                Node.ReleaseMouseCapture();
                Node.Cursor = Cursors.Hand;
                Aim();
            };
            Update(todo);
        }

        /// <summary>새로 읽은 할 일로 맞춘다. 끝냈으면 쏘아 올리고, 체크를 풀었으면 입력창 밑 아무 데로나 순간이동</summary>
        public void Update(TodoStore.Todo todo)
        {
            Todo = todo;
            Text.Text = todo.Content;
            var now = IsDone(todo);
            Css.Remove(Text, "todo-text-overdue");
            if (todo.Overdue && !now)
                Css.Add(Text, "todo-text-overdue");
            Css.SetInline(Node, "-fx-border-color: " + owner.pane.ColorOf(todo) + ";");
            Clover.Set(now);
            var changed = now != Done;
            Done = now;
            if (!changed || !Placed)
                return;
            Dragging = false;
            Node.Cursor = Cursors.Hand;
            if (now)
                Launch();
            else
            {
                Land();
                owner.Scatter(this, owner.Band(false));
                Aim();
                Place();
            }
        }

        public void Launch()
        {
            Land();
            owner.AimLaunch(this);
            LaunchTime = 0;
            Speed = 0;
            Launched = 0;
            State = State.Launch;
            var color = TodoPane.ColorOf(owner.pane.ColorOf(Todo));
            var brush = new RadialGradientBrush { Center = new Point(0.5, 0.5), GradientOrigin = new Point(0.5, 0.5), RadiusX = 0.5, RadiusY = 0.5 };
            brush.GradientStops.Add(new GradientStop(DeriveColor(color, 1.1, 0.9), 0));
            brush.GradientStops.Add(new GradientStop(DeriveColor(color, 1.2, 0.6), 0.45));
            brush.GradientStops.Add(new GradientStop(DeriveColor(color, 1.2, 0.25), 0.75));
            brush.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
            brush.Freeze();
            Flame = new Border { Background = brush, IsHitTestVisible = false, Opacity = 0, RenderTransformOrigin = new Point(0.5, 0.5) };
            Panel.SetZIndex(Flame, Panel.GetZIndex(Node) - 1);
            owner.Children.Insert(Math.Max(0, owner.Children.IndexOf(Node)), Flame);
            FlameAt();
        }

        /// <summary>타원 빛을 풍선에 붙인다 — 풍선이 한가운데, 긴 축이 가는 쪽, 빠를수록 길다</summary>
        public void FlameAt()
        {
            if (Flame == null)
                return;
            var w = Width * TrailWide;
            var h = Height * TrailLong + Speed * TrailPerSpeed;
            Flame.Width = w;
            Flame.Height = h;
            SetLeft(Flame, X + Width / 2 - w / 2);
            SetTop(Flame, Y + Height / 2 - h / 2);
            Flame.RenderTransform = new RotateTransform(Math.Atan2(LaunchDx, -LaunchDy) * 180 / Math.PI);
        }

        public void Land()
        {
            if (Flame != null)
                owner.Children.Remove(Flame);
            Flame = null;
            State = State.Wander;
        }

        public void Aim()
        {
            var angle = owner.random.NextDouble() * Math.PI * 2;
            Dx = Math.Cos(angle);
            Dy = Math.Sin(angle);
        }

        public double Width
        {
            get
            {
                if (Node.ActualWidth > 0)
                    return Node.ActualWidth;
                Node.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                return Node.DesiredSize.Width;
            }
        }

        public double Height
        {
            get
            {
                if (Node.ActualHeight > 0)
                    return Node.ActualHeight;
                Node.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                return Node.DesiredSize.Height;
            }
        }

        public void Place()
        {
            SetLeft(Node, X);
            SetTop(Node, Y);
        }

        public double OverdueFactor()
        {
            if (Done || !Todo.Overdue)
                return 1;
            if (!DateOnly.TryParse(Todo.OverdueSince, out var since))
                return 1 + OverdueStep;
            var days = TodoStore.Today().DayNumber - since.DayNumber;
            return 1 + OverdueStep * Math.Max(1, Math.Min(OverdueCap, days));
        }
    }

    private readonly TodoPane pane;
    private readonly Random random = new();
    private readonly Dictionary<string, Bubble> bubbles = new();
    private FrameworkElement? input;
    private Point? mouse;
    private TimeSpan last = TimeSpan.Zero;
    private bool running;
    private int topZ;

    public AuroraTodos(TodoPane pane)
    {
        this.pane = pane;
        // 빈 데는 뒤(빛)로 흘려보낸다 — 풍선만 잡힌다 (Canvas 바탕이 없으면 맞지 않는다)
        Background = null;
        ClipToBounds = false;
        pane.AddOnRender(Sync);
        Loaded += (_, _) => Running();
        Unloaded += (_, _) => Running();
        IsVisibleChanged += (_, _) => Running();
        Sync();
    }

    /// <summary>칸을 가를 입력창</summary>
    public void SetInput(FrameworkElement input) => this.input = input;

    private void Running()
    {
        var want = IsVisible && IsLoaded;
        if (want == running)
            return;
        running = want;
        last = TimeSpan.Zero;
        if (want)
            CompositionTarget.Rendering += OnFrame;
        else
            CompositionTarget.Rendering -= OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        if (e is not RenderingEventArgs r)
            return;
        var dt = last == TimeSpan.Zero ? 0 : Math.Min(0.05, (r.RenderingTime - last).TotalSeconds);
        if (r.RenderingTime == last)
            return;
        last = r.RenderingTime;
        mouse = Pointer();
        Step(dt);
    }

    /// <summary>지금 OS 커서 자리를 이 판 좌표로 — 풍선 위가 아니어도 가까이 오면 느려지게</summary>
    private Point? Pointer()
    {
        try
        {
            if (PresentationSource.FromVisual(this) == null)
                return null;
            return Mouse.GetPosition(this);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>TodoPane 의 오늘 할 일에 맞춘다 — 있던 풍선은 자리를 지키고, 새 건 제 칸 아무 데나, 없어진 건 뺀다</summary>
    private void Sync()
    {
        var seen = new HashSet<string>();
        foreach (var todo in pane.Todos)
        {
            if (string.IsNullOrEmpty(todo.Id) || !seen.Add(todo.Id))
                continue;
            if (bubbles.TryGetValue(todo.Id, out var bubble))
                bubble.Update(todo);
            else
            {
                bubble = new Bubble(this, todo);
                bubbles[todo.Id] = bubble;
                Children.Add(bubble.Node);
            }
        }
        foreach (var id in bubbles.Keys.Where(id => !seen.Contains(id)).ToList())
        {
            var bubble = bubbles[id];
            bubbles.Remove(id);
            bubble.Land();
            Children.Remove(bubble.Node);
        }
    }

    private static bool IsDone(TodoStore.Todo todo) => todo.Done || todo.DoneOn != null;

    /// <summary>제 칸 [왼, 오른, 위, 아래] — 끝낸 건 입력창 위, 안 한 건 입력창 밑</summary>
    private double[] Band(bool done)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        double top = h / 2, bottom = h / 2;
        if (input != null && input.IsVisible && PresentationSource.FromVisual(input) != null && PresentationSource.FromVisual(this) != null)
        {
            try
            {
                var at = input.TransformToVisual(this).TransformBounds(new Rect(0, 0, input.ActualWidth, input.ActualHeight));
                top = at.Top;
                bottom = at.Bottom;
            }
            catch (InvalidOperationException)
            {
            }
        }
        var left = EdgeX;
        var right = Math.Max(left + 1, w - EdgeX);
        return done
            ? new[] { left, right, EdgeY, Math.Max(EdgeY + 1, top - InputGap) }
            : new[] { left, right, bottom + InputGap, Math.Max(bottom + InputGap + 1, h - EdgeY) };
    }

    private void Step(double dt)
    {
        if (ActualWidth <= 0 || ActualHeight <= 0)
            return;
        var high = Band(true);
        var low = Band(false);
        foreach (var b in bubbles.Values)
        {
            var bw = b.Width;
            var bh = b.Height;
            var band = b.Done ? high : low;
            if (!b.Placed)
            {
                if (bw <= 0)
                    continue;
                Scatter(b, band);
                b.Placed = true;
                b.Place();
                continue;
            }
            if (b.Dragging)
                continue;
            switch (b.State)
            {
                case State.Launch:
                    b.LaunchTime += dt;
                    if (b.LaunchTime < LaunchPause)
                        b.Flame!.Opacity = b.LaunchTime / LaunchPause;
                    else
                    {
                        var left = b.LaunchLength - b.Launched;
                        var brake = Math.Sqrt(2 * LaunchDecel * Math.Max(0, left));
                        b.Speed = Math.Max(LaunchCrawl, Math.Min(Math.Min(LaunchSpeed, b.Speed + LaunchAccel * dt), brake));
                        b.Launched = Math.Min(b.LaunchLength, b.Launched + b.Speed * dt);
                        b.X = b.FromX + b.LaunchDx * b.Launched;
                        b.Y = b.FromY + b.LaunchDy * b.Launched;
                        var gone = b.LaunchLength <= 0 ? 1 : b.Launched / b.LaunchLength;
                        b.Flame!.Opacity = Clamp(1 - gone, 0, 1);
                        if (b.Launched >= b.LaunchLength)
                        {
                            b.Land();
                            b.Factor = 1;
                            b.Aim();
                        }
                    }
                    b.FlameAt();
                    break;
                case State.Wander:
                    if (mouse == null || mouse.Value.Y >= high[3] + InputGap)
                        b.Factor = MouseFactor(b.X + bw / 2, b.Y + bh / 2);
                    var speed = BaseSpeed * b.OverdueFactor() * b.Factor;
                    b.X += b.Dx * speed * dt;
                    b.Y += b.Dy * speed * dt;
                    Bounce(b, band, bw, bh);
                    KeepInGlow(b, true);
                    Bounce(b, band, bw, bh);
                    break;
            }
            b.Place();
        }
        Collide(high, true);
        Collide(low, false);
    }

    /// <summary>쏘아 올릴 쪽과 길이 — "풍선 → 오로라 가운데" 와 "연직 위" 의 사이각 이등분선을 따라 위 칸 아무 높이까지</summary>
    private void AimLaunch(Bubble b)
    {
        var bw = b.Width;
        var bh = b.Height;
        var cx = b.X + bw / 2;
        var cy = b.Y + bh / 2;
        var ux = ActualWidth / 2 - cx;
        var uy = ActualHeight / 2 - cy;
        var len = Math.Sqrt(ux * ux + uy * uy);
        double dx = 0, dy = -1;
        if (len > 0)
        {
            var sx = ux / len;
            var sy = uy / len - 1;
            var sl = Math.Sqrt(sx * sx + sy * sy);
            if (sl > 1e-6)
            {
                dx = sx / sl;
                dy = sy / sl;
            }
        }
        b.FromX = b.X;
        b.FromY = b.Y;
        b.LaunchDx = dx;
        b.LaunchDy = dy;
        var high = Band(true);
        var top = high[2];
        var bottom = Math.Max(top, high[3] - bh);
        double fallback = -1;
        for (var tries = 0; tries < 40; tries++)
        {
            var ty = tries < 20 ? top + random.NextDouble() * (bottom - top) : bottom - (bottom - top) * (tries - 20) / 20.0;
            var t = (b.Y - ty) / -dy;
            if (t <= 0)
                continue;
            var tx = b.X + dx * t;
            if (tx < high[0] || tx > high[1] - bw)
                continue;
            if (GlowSpot(tx + bw / 2, ty + bh / 2) <= 1)
            {
                b.LaunchLength = t;
                return;
            }
            if (fallback < 0)
                fallback = t;
        }
        b.LaunchLength = fallback >= 0 ? fallback : Math.Max(0, (b.Y - bottom) / -dy);
    }

    private void Scatter(Bubble b, double[] band)
    {
        var bw = b.Width;
        var bh = b.Height;
        for (var tries = 0; tries < 20; tries++)
        {
            b.X = band[0] + random.NextDouble() * Math.Max(0, band[1] - band[0] - bw);
            b.Y = band[2] + random.NextDouble() * Math.Max(0, band[3] - band[2] - bh);
            if (GlowSpot(b.X + bw / 2, b.Y + bh / 2) <= 1)
                break;
        }
        KeepInGlow(b, false);
    }

    private double GlowSpot(double cx, double cy)
    {
        var u = (cx - ActualWidth / 2) / (ActualWidth * GlowRadius);
        var v = (cy - ActualHeight / 2) / (ActualHeight * GlowRadius);
        return u * u + v * v;
    }

    /// <summary>풍선 가운데가 빛 타원 밖으로 나가면 테두리로 당겨 넣고, reflect 면 타원 벽에 튕긴다</summary>
    private void KeepInGlow(Bubble b, bool reflect)
    {
        var a = ActualWidth * GlowRadius;
        var r = ActualHeight * GlowRadius;
        if (a <= 0 || r <= 0)
            return;
        var bw = b.Width;
        var bh = b.Height;
        var u = (b.X + bw / 2 - ActualWidth / 2) / a;
        var v = (b.Y + bh / 2 - ActualHeight / 2) / r;
        var k = u * u + v * v;
        if (k <= 1)
            return;
        var scale = 1 / Math.Sqrt(k);
        b.X = ActualWidth / 2 + u * scale * a - bw / 2;
        b.Y = ActualHeight / 2 + v * scale * r - bh / 2;
        if (!reflect)
            return;
        var nx = u / a;
        var ny = v / r;
        var len = Math.Sqrt(nx * nx + ny * ny);
        nx /= len;
        ny /= len;
        var dot = b.Dx * nx + b.Dy * ny;
        if (dot > 0)
        {
            b.Dx -= 2 * dot * nx;
            b.Dy -= 2 * dot * ny;
        }
    }

    private double MouseFactor(double cx, double cy)
    {
        if (mouse is not { } m)
            return 1;
        var d = Math.Sqrt((m.X - cx) * (m.X - cx) + (m.Y - cy) * (m.Y - cy));
        return Clamp(d / SlowRadius, MinFactor, 1);
    }

    private static void Bounce(Bubble b, double[] band, double bw, double bh)
    {
        var maxX = Math.Max(band[0], band[1] - bw);
        var maxY = Math.Max(band[2], band[3] - bh);
        if (b.X < band[0])
        {
            b.X = band[0];
            b.Dx = Math.Abs(b.Dx);
        }
        else if (b.X > maxX)
        {
            b.X = maxX;
            b.Dx = -Math.Abs(b.Dx);
        }
        if (b.Y < band[2])
        {
            b.Y = band[2];
            b.Dy = Math.Abs(b.Dy);
        }
        else if (b.Y > maxY)
        {
            b.Y = maxY;
            b.Dy = -Math.Abs(b.Dy);
        }
    }

    private void Collide(double[] band, bool done)
    {
        var list = bubbles.Values.Where(b => b.Placed && b.State == State.Wander && b.Done == done).ToList();
        for (var i = 0; i < list.Count; i++)
        {
            for (var j = i + 1; j < list.Count; j++)
            {
                var a = list[i];
                var b = list[j];
                var ox = Math.Min(a.X + a.Width, b.X + b.Width) - Math.Max(a.X, b.X);
                var oy = Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y);
                if (ox <= 0 || oy <= 0)
                    continue;
                if (ox < oy)
                    Push(a, b, a.X + a.Width / 2 < b.X + b.Width / 2, ox, true);
                else
                    Push(a, b, a.Y + a.Height / 2 < b.Y + b.Height / 2, oy, false);
                foreach (var c in new[] { a, b })
                {
                    Bounce(c, band, c.Width, c.Height);
                    c.Place();
                }
            }
        }
    }

    private static void Push(Bubble a, Bubble b, bool aFirst, double overlap, bool horizontal)
    {
        var first = aFirst ? a : b;
        var second = aFirst ? b : a;
        var share = first.Dragging || second.Dragging ? overlap : overlap / 2;
        if (!first.Dragging)
        {
            if (horizontal)
            {
                first.X -= share;
                first.Dx = -Math.Abs(first.Dx);
            }
            else
            {
                first.Y -= share;
                first.Dy = -Math.Abs(first.Dy);
            }
        }
        if (!second.Dragging)
        {
            if (horizontal)
            {
                second.X += share;
                second.Dx = Math.Abs(second.Dx);
            }
            else
            {
                second.Y += share;
                second.Dy = Math.Abs(second.Dy);
            }
        }
    }

    /// <summary>JavaFX Color.deriveColor(0, 1, brightness, opacity) — 밝기 · 불투명도에 곱한다</summary>
    private static Color DeriveColor(Color c, double brightness, double opacity)
    {
        var (h, s, v) = CssValues.ToHsb(c.R / 255.0, c.G / 255.0, c.B / 255.0);
        return CssValues.FromHsb(h, s, Math.Min(1, v * brightness), Math.Min(1, c.A / 255.0 * opacity));
    }

    private static double Clamp(double v, double min, double max) => Math.Max(min, Math.Min(max, v));
}
