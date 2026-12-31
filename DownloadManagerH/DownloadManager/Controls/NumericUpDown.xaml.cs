using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace DownloadManagerH.Controls
{
    public partial class NumericUpDown : UserControl
    {
        public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
            nameof(Value), typeof(int), typeof(NumericUpDown),
            new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnValueChanged, CoerceNumber));

        public static readonly DependencyProperty MinProperty = DependencyProperty.Register(
            nameof(Min), typeof(int), typeof(NumericUpDown), new PropertyMetadata(0, OnBoundsChanged));

        public static readonly DependencyProperty MaxProperty = DependencyProperty.Register(
            nameof(Max), typeof(int), typeof(NumericUpDown), new PropertyMetadata(5, OnBoundsChanged));

        public int Value
        {
            get => (int)GetValue(ValueProperty);
            set => SetValue(ValueProperty, value);
        }
        public int Min
        {
            get => (int)GetValue(MinProperty);
            set => SetValue(MinProperty, value);
        }
        public int Max
        {
            get => (int)GetValue(MaxProperty);
            set => SetValue(MaxProperty, value);
        }

        public NumericUpDown()
        {
            InitializeComponent();
            CoerceValue(ValueProperty);
            txtValue.Text = Value.ToString();
            txtValue.PreviewTextInput += TxtValue_PreviewTextInput;
            txtValue.LostFocus += TxtValue_LostFocus;
            txtValue.PreviewKeyDown += (_, e) =>
            {
                if (e.Key is not (Key.Up or Key.Down or Key.Enter)) return;
                TxtValue_LostFocus(txtValue, e);
                if (e.Key == Key.Up) BtnUp_Click(this, e);
                if (e.Key == Key.Down) BtnDown_Click(this, e);
                txtValue.SelectAll();
                e.Handled = true;
            };
            DataObject.AddPastingHandler(txtValue, OnPaste);
        }

        private static object CoerceNumber(DependencyObject d, object value)
        {
            var ctrl = (NumericUpDown)d;
            return Math.Clamp((int)value, ctrl.Min, Math.Max(ctrl.Min, ctrl.Max));
        }

        private static void OnBoundsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var ctrl = (NumericUpDown)d;
            ctrl.CoerceValue(ValueProperty);
        }

        private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is NumericUpDown ctrl && ctrl.txtValue != null)
                ctrl.txtValue.Text = ((int)e.NewValue).ToString();
        }

        private void BtnUp_Click(object sender, RoutedEventArgs e)
        {
            if (Value < Max) SetCurrentValue(ValueProperty, Value + 1);
        }
        private void BtnDown_Click(object sender, RoutedEventArgs e)
        {
            if (Value > Min) SetCurrentValue(ValueProperty, Value - 1);
        }
        private static bool ParseNumber(string text, out int number)
        {
            var digits = text.Select(c => c switch
            {
                >= '۰' and <= '۹' => (char)('0' + c - '۰'),
                >= '٠' and <= '٩' => (char)('0' + c - '٠'),
                _ => c
            });
            return int.TryParse(new string(digits.ToArray()), out number);
        }

        private void TxtValue_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            e.Handled = !ParseNumber(e.Text, out _);
        }
        private void TxtValue_LostFocus(object sender, RoutedEventArgs e)
        {
            if (ParseNumber(txtValue.Text, out int v))
            {
                if (v < Min) v = Min;
                if (v > Max) v = Max;
                SetCurrentValue(ValueProperty, v);
                txtValue.Text = Value.ToString();
            }
            else
            {
                txtValue.Text = Value.ToString();
            }
        }
        private void OnPaste(object sender, DataObjectPastingEventArgs e)
        {
            if (e.DataObject.GetDataPresent(typeof(string)))
            {
                string text = (string)e.DataObject.GetData(typeof(string));
                if (!ParseNumber(text, out _))
                    e.CancelCommand();
            }
            else
            {
                e.CancelCommand();
            }
        }
    }
} 