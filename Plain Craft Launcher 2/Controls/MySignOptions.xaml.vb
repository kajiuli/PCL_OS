Imports System.Text.RegularExpressions

''' <summary>
''' 签名前的小选项窗：改版本号、是否加密（混淆）、混淆开哪几项。
''' </summary>
Public Class MySignOptions

    Public Property ChangeVersion As Boolean
    Public Property NewVersion As String = ""
    Public Property Obfuscate As Boolean
    Public Property ObfConstants As Boolean = True
    Public Property ObfCtrlFlow As Boolean = True
    Public Property ObfResources As Boolean = True
    Public Property ObfAntiDebug As Boolean
    Public Property AntiTamper As Boolean
    Public Property ExportHash As Boolean

    Public Sub New(Optional defaultVersion As String = "")
        InitializeComponent()
        TxtVersion.Text = defaultVersion
        ChkConstants.Checked = True
        ChkCtrlFlow.Checked = True
        ChkResources.Checked = True
        AddHandler ChkVersion.Change, AddressOf ChkVersion_Changed
        AddHandler ChkObfuscate.Change, AddressOf ChkObfuscate_Changed
        AddHandler BtnOk.Click, AddressOf BtnOk_Click
        AddHandler BtnCancel.Click, AddressOf BtnCancel_Click
        '改了输入就把上一次的错误提示撤掉，否则红字一直挂着像没生效
        AddHandler TxtVersion.TextChanged,
            Sub(Sender As Object, E As System.Windows.Controls.TextChangedEventArgs) TxtError.Visibility = System.Windows.Visibility.Collapsed
        AddHandler ChkVersion.Change,
            Sub(Sender As Object, User As Boolean) TxtError.Visibility = System.Windows.Visibility.Collapsed
        AddHandler ChkObfuscate.Change,
            Sub(Sender As Object, User As Boolean) TxtError.Visibility = System.Windows.Visibility.Collapsed
        '确保窗口显示时抢到输入焦点，否则点按钮没反应
        AddHandler Me.Loaded,
            Sub()
                Try
                    Activate()
                    Focus()
                    Logger.Info($"签名选项窗口已显示：{ActualWidth}x{ActualHeight} IsEnabled={IsEnabled} HitTest={IsHitTestVisible} Active={IsActive}")
                Catch
                End Try
                '0.8 秒后再看一次：布局和动画都稳定了，这时还点不动就说明不是加载期的临时状态
                RunInNewThread(
                    Sub()
                        Threading.Thread.Sleep(800)
                        RunInUi(
                            Sub()
                                Try
                                    Logger.Info($"签名选项窗口 0.8s：{ActualWidth}x{ActualHeight} IsEnabled={IsEnabled} HitTest={IsHitTestVisible} Active={IsActive} Owner={(If(Owner Is Nothing, "无", "有"))} Focused={(If(Keyboard.FocusedElement Is Nothing, "无", Keyboard.FocusedElement.GetType.Name))}")
                                Catch
                                End Try
                            End Sub)
                    End Sub, "SignOpt 诊断")
            End Sub

        '诊断：确认鼠标事件到底有没有到达这个窗口，以及被哪个元素接住
        AddHandler Me.PreviewMouseDown,
            Sub(Sender As Object, E As MouseButtonEventArgs)
                Try
                    Dim Src As Object = E.OriginalSource
                    Dim SrcName As String = ""
                    If TypeOf Src Is FrameworkElement Then SrcName = CType(Src, FrameworkElement).Name
                    Logger.Info($"签名选项 鼠标按下：{If(Src Is Nothing, "无", Src.GetType.Name)}/{SrcName} 位置={E.GetPosition(Me)}")
                Catch
                End Try
            End Sub
        AddHandler Me.PreviewMouseUp,
            Sub(Sender As Object, E As MouseButtonEventArgs)
                Try
                    Dim Src As Object = E.OriginalSource
                    Dim SrcName As String = ""
                    If TypeOf Src Is FrameworkElement Then SrcName = CType(Src, FrameworkElement).Name
                    Logger.Info($"签名选项 鼠标抬起：{If(Src Is Nothing, "无", Src.GetType.Name)}/{SrcName}")
                Catch
                End Try
            End Sub
        AddHandler Me.Activated, Sub() Logger.Info("签名选项 窗口已激活")
        AddHandler Me.Deactivated, Sub() Logger.Info("签名选项 窗口失去激活")
    End Sub

    Private Sub PanBack_MouseLeftButtonDown(sender As Object, e As MouseButtonEventArgs)
        '诊断：内容区里的每次按下都会冒泡到这里。如果日志里点复选框也出现这条，
        '说明 DragMove 把这次点击吃掉了，控件永远收不到抬起
        Try
            Logger.Info($"签名选项 拖动区被按下：源={If(e.OriginalSource Is Nothing, "无", e.OriginalSource.GetType.Name)} 位置={e.GetPosition(Me)}")
        Catch
        End Try
        Try
            DragMove()
        Catch
        End Try
    End Sub

    Private Sub ChkVersion_Changed(sender As Object, user As Boolean)
        TxtVersion.IsEnabled = ChkVersion.Checked
        If ChkVersion.Checked Then
            TxtVersion.Focus()
            TxtVersion.SelectAll()
        End If
    End Sub

    Private Sub ChkObfuscate_Changed(sender As Object, user As Boolean)
        PanObf.IsEnabled = ChkObfuscate.Checked
    End Sub

    Private Sub ShowError(Message As String)
        TxtError.Text = Message
        TxtError.Visibility = System.Windows.Visibility.Visible
    End Sub

    Private Sub BtnOk_Click(sender As Object, e As MouseButtonEventArgs)
        TxtError.Visibility = System.Windows.Visibility.Collapsed
        ChangeVersion = ChkVersion.Checked
        If ChangeVersion Then
            Dim Value As String = If(TxtVersion.Text, "").Trim()
            If Not Regex.IsMatch(Value, "^\d+(\.\d+){0,3}(-[0-9A-Za-z\.]+)?$") Then
                ShowError("版本号只能由数字和点组成，例如 0.0.6 或 1.2.0")
                Return
            End If
            NewVersion = Value
        End If
        Obfuscate = ChkObfuscate.Checked
        ObfConstants = ChkConstants.Checked
        ObfCtrlFlow = ChkCtrlFlow.Checked
        ObfResources = ChkResources.Checked
        ObfAntiDebug = ChkAntiDebug.Checked
        AntiTamper = ChkAntiTamper.Checked
        ExportHash = ChkExportHash.Checked
        If Obfuscate AndAlso Not (ObfConstants OrElse ObfCtrlFlow OrElse ObfResources OrElse ObfAntiDebug) Then
            ShowError("勾了加密，但一项都没选，至少要选一项。")
            Return
        End If
        DialogResult = True
    End Sub

    Private Sub BtnCancel_Click(sender As Object, e As MouseButtonEventArgs)
        DialogResult = False
    End Sub

End Class
