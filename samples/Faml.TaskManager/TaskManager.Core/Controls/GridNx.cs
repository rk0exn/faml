using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace TaskManager.Core.Controls;

public enum HitTestType
{
	HTERROR = -2,
	HTRANSPARENT = -1,
	HTNOWHERE = 0,
	HTCLIENT = 1,
	HTCAPTION = 2,
	HTSYSMENU = 3,
	HTSIZE = 4,
	HTGROWBOX = 4,
	HTMENU = 5,
	HTHSCROLL = 6,
	HTVSCROLL = 7,
	HTMINBUTTON = 8,
	HTREDUCE = 8,
	HTMAXBUTTON = 9,
	HTZOOM = 9,
	HTLEFT = 10,
	HTRIGHT = 11,
	HTTOP = 12,
	HTTOPLEFT = 13,
	HTTOPRIGHT = 14,
	HTBOTTOM = 15,
	HTBOTTOMLEFT = 16,
	HTBOTTOMRIGHT = 17,
	HTBORDER = 18,
	HTCLOSE = 20,
	HTHELP = 21
}

public sealed class GridNx : Grid
{
	[StructLayout(LayoutKind.Sequential)]
	private struct RECT
	{
		public int left;
		public int top;
		public int right;
		public int bottom;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct TITLEBARINFOEX
	{
		public uint cbSize;
		public RECT rcTitlear;

		[MarshalAs(UnmanagedType.ByValArray, SizeConst = 6)]
		public uint[] rgstate;

		[MarshalAs(UnmanagedType.ByValArray, SizeConst = 6)]
		public RECT[] rgrect;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct POINT
	{
		public int X;
		public int Y;
	}

	[DllImport("user32")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool ClientToScreen(nint hWnd, ref POINT lpPoint);

	private HwndSource _source = null;
	private Window _window = null;
	private Button _currentHoverButton = null;
	private Button _currentPressedButton = null;

	public static readonly DependencyProperty IsMaximizableProperty = DependencyProperty.Register("IsMaximizable", typeof(bool), typeof(GridNx), new PropertyMetadata(true));
	public bool IsMaximizable
	{
		get => (bool)GetValue(IsMaximizableProperty);
		set => SetValue(IsMaximizableProperty, value);
	}

	public static readonly DependencyProperty SystemButtonHitTestProperty = DependencyProperty.RegisterAttached("SystemButtonHitTest", typeof(HitTestType), typeof(GridNx), new PropertyMetadata(HitTestType.HTNOWHERE));

	public static void SetSystemButtonHitTest(UIElement element, HitTestType value) => element.SetValue(SystemButtonHitTestProperty, value);

	public static HitTestType GetSystemButtonHitTest(UIElement element) => (HitTestType)element.GetValue(SystemButtonHitTestProperty);

	public static readonly DependencyProperty IsNCMouseOverProperty = DependencyProperty.RegisterAttached("IsNCMouseOver", typeof(bool), typeof(GridNx), new PropertyMetadata(false));

	public static void SetIsNCMouseOver(Button button, bool value) => button.SetValue(IsNCMouseOverProperty, value);

	public static bool GetIsNCMouseOver(Button button) => (bool)button.GetValue(IsNCMouseOverProperty);

	public static readonly DependencyProperty IsNCPressedProperty = DependencyProperty.RegisterAttached("IsNCPressed", typeof(bool), typeof(GridNx), new PropertyMetadata(false));

	public static void SetIsNCPressed(Button button, bool value)
	{
		button.SetValue(IsNCPressedProperty, value);
	}

	public static bool GetIsNCPressed(Button button)
	{
		return (bool)button.GetValue(IsNCPressedProperty);
	}

	private void AtMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
	{
		if (e.Handled) return;
		if (e.ClickCount == 1 && e.OriginalSource == this)
		{
			try
			{
				_window?.DragMove();
			}
			catch { }
		}
	}

	private bool IsMousePositionWithin(nint lParam)
	{
		try
		{
			var screenPos = new Point(unchecked((short)(long)(lParam & 0xFFFF)), unchecked((short)((long)(lParam >> 16) & 0xFFFF)));
			var clientPos = PointFromScreen(screenPos);
			return new Rect(0, 0, ActualWidth, ActualHeight).Contains(clientPos);
		}
		catch
		{
			return false;
		}
	}

	private Button FindSystemButton(nint lParam)
	{
		try
		{
			var screenPos = new Point(unchecked((short)(long)(lParam & 0xFFFF)), unchecked((short)((long)(lParam >> 16) & 0xFFFF)));
			var clientPoint = PointFromScreen(screenPos);
			if (clientPoint.X < 0 || clientPoint.Y < 0 || clientPoint.X >= ActualWidth || clientPoint.Y > ActualHeight) return null;
			var hitElement = InputHitTest(clientPoint) as DependencyObject;
			while (hitElement != null)
			{
				if (hitElement is Button btn)
				{
					var hitTest = GetSystemButtonHitTest(btn);
					if (hitTest == HitTestType.HTNOWHERE || btn.ActualWidth <= 0 || btn.ActualHeight <= 0)
					{
						hitElement = VisualTreeHelper.GetParent(hitElement);
						continue;
					}
					var transform = btn.TransformToAncestor(this);
					var rect = transform.TransformBounds(new Rect(0, 0, btn.ActualWidth, btn.ActualHeight));
					if (rect.Contains(clientPoint)) return btn;
				}
				hitElement = VisualTreeHelper.GetParent(hitElement);
			}
		}
		catch { }
		return null;
	}

	private void UpdateButtonHoverState(Button newHoverButton)
	{
		if (_currentHoverButton != newHoverButton)
		{
			if (_currentHoverButton != null)
			{
				SetIsNCMouseOver(_currentHoverButton, false);
				_currentHoverButton.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0)
				{
					RoutedEvent = Mouse.MouseLeaveEvent
				});
			}
			_currentHoverButton = newHoverButton;
			if (_currentHoverButton != null)
			{
				SetIsNCMouseOver(_currentHoverButton, true);
				_currentHoverButton.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0)
				{
					RoutedEvent = Mouse.MouseEnterEvent
				});
			}
		}
	}

	private void UpdateButtonPressedState(Button newPressedButton, bool isPressed)
	{
		if (isPressed)
		{
			if (_currentPressedButton != newPressedButton)
			{
				if (_currentPressedButton != null) SetIsNCPressed(_currentPressedButton, false);
				_currentPressedButton = newPressedButton;
				if (_currentPressedButton != null) SetIsNCPressed(_currentPressedButton, true);
			}
		}
		else
		{
			if (_currentPressedButton != null)
			{
				SetIsNCPressed(_currentPressedButton, false);
				_currentPressedButton = null;
			}
		}
	}

	private HitTestType? ResizeHitTest(nint lParam)
	{
		var window = _window ?? Window.GetWindow(this);
		if (window == null || window.WindowState != WindowState.Normal || window.ResizeMode is ResizeMode.NoResize or ResizeMode.CanMinimize) return null;
		var border = System.Windows.Shell.WindowChrome.GetWindowChrome(window)?.ResizeBorderThickness ?? SystemParameters.WindowResizeBorderThickness;
		var screenPos = new Point(unchecked((short)(long)(lParam & 0xFFFF)), unchecked((short)((long)(lParam >> 16) & 0xFFFF)));
		var p = window.PointFromScreen(screenPos);
		bool top = p.Y < border.Top, left = p.X < border.Left, right = p.X >= window.ActualWidth - border.Right;
		if (top) return left ? HitTestType.HTTOPLEFT : right ? HitTestType.HTTOPRIGHT : HitTestType.HTTOP;
		if (left) return HitTestType.HTLEFT;
		if (right) return HitTestType.HTRIGHT;
		return null;
	}

	private bool IsWithinTitleBar(nint lParam)
	{
		var screenPos = new Point(unchecked((short)(long)(lParam & 0xFFFF)), unchecked((short)((long)(lParam >> 16) & 0xFFFF)));
		var clientPos = PointFromScreen(screenPos);
		return clientPos.Y >= 0 && clientPos.Y <= ActualHeight;
	}

	private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
	{
		switch (msg)
		{
			case 0x84:
				if (IsMousePositionWithin(lParam) && IsWithinTitleBar(lParam))
				{
					// The window's resize border overlaps the title bar: resizing from the top edge, the top corners and the
					// side edges wins over moving the window (as WindowChrome's own hit test does).
					if (ResizeHitTest(lParam) is HitTestType resize)
					{
						handled = true;
						return (nint)resize;
					}
					var btn = FindSystemButton(lParam);
					UpdateButtonHoverState(btn);
					if (btn != null)
					{
						handled = true;
						return (nint)GetSystemButtonHitTest(btn);
					}
					handled = true;
					return (nint)HitTestType.HTCAPTION;
				}
				break;
			case 0xa0:
			case 0x200:
				{
					nint actualScreenLParam = lParam;
					if (msg == 0x200)
					{
						var point = new POINT { X = unchecked((short)(long)lParam), Y = unchecked((short)((long)lParam >> 16)) };
						ClientToScreen(hwnd, ref point);
						actualScreenLParam = (nint)((point.Y << 16) | (point.X & 0xFFFF));
					}
					var pressed = _currentPressedButton;
					if (IsMousePositionWithin(actualScreenLParam))
					{
						var btn = FindSystemButton(actualScreenLParam);
						UpdateButtonHoverState(btn);
						if (pressed != null)
						{
							if (btn != pressed)
							{
								UpdateButtonPressedState(null, false);
							}
						}
					}
					else
					{
						UpdateButtonHoverState(null);
						if (pressed != null)
						{
							UpdateButtonPressedState(null, false);
						}
					}
				}
				break;
			case 0xa1:
				if (IsMousePositionWithin(lParam))
				{
					var btn = FindSystemButton(lParam);
					if (btn != null)
					{
						UpdateButtonPressedState(btn, true);
						handled = true;
					}
				}
				break;
			case 0xa2:
				{
					if (_currentPressedButton != null)
					{
						var pressed = _currentPressedButton;
						var btn = FindSystemButton(lParam);
						if (btn == pressed)
						{
							pressed.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
						}
						UpdateButtonPressedState(null, false);
						handled = true;
					}
				}
				break;
			case 0x2a2:
				UpdateButtonHoverState(null);
				break;
			case 0xA3:
				if (IsMousePositionWithin(lParam))
				{
					var btn = FindSystemButton(lParam);
					if (btn == null)
					{
						if (_window != null && IsMaximizable) _window.WindowState = _window.WindowState == WindowState.Normal ? WindowState.Maximized : WindowState.Normal;
						handled = true;
					}
				}
				break;
			case 0x33f:
				try
				{
					var tbi = Marshal.PtrToStructure<TITLEBARINFOEX>(lParam);
					var btn = FindVisualChildren<Button>(this).FirstOrDefault(b => GetSystemButtonHitTest(b) == (HitTestType)9);
					if (btn is FrameworkElement fe)
					{
						var topLeft = fe.PointToScreen(new Point(0, 0));
						var bottomRight = fe.PointToScreen(new Point(fe.ActualWidth, fe.ActualHeight));
						tbi.rgrect[3] = new RECT
						{
							left = (int)Math.Round(topLeft.X),
							top = (int)Math.Round(topLeft.Y),
							right = (int)Math.Round(bottomRight.X),
							bottom = (int)Math.Round(bottomRight.Y)
						};
						Marshal.StructureToPtr(tbi, lParam, false);
						return 0;
					}
				}
				catch { }
				break;
		}
		return 0;
	}

	private static IEnumerable<T> FindVisualChildren<T>(DependencyObject parent) where T : DependencyObject
	{
		for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
		{
			var child = VisualTreeHelper.GetChild(parent, i);
			if (child is T t) yield return t;
			foreach (var c in FindVisualChildren<T>(child)) yield return c;
		}
	}

	private void AtUnloaded(object sender, RoutedEventArgs e)
	{
		_source?.RemoveHook(WndProc);
		_source = null;
		MouseLeftButtonDown -= AtMouseLeftButtonDown;
	}

	private void AtLoaded(object sender, RoutedEventArgs e)
	{
		_source = (HwndSource)PresentationSource.FromVisual(this);
		_window = Window.GetWindow(this);
		_source?.AddHook(WndProc);
		MouseLeftButtonDown += AtMouseLeftButtonDown;
	}

	public GridNx()
	{
		if (!DesignerProperties.GetIsInDesignMode(this))
		{
			Loaded += AtLoaded;
			Unloaded += AtUnloaded;
		}
	}
}
