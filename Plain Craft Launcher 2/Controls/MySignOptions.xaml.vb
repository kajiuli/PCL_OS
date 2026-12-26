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
    '内置同步码：可以填多个（一行一个），写进 exe 后玩家打开启动器就能直接同步，不用问服主要码
    Public Property BuiltinSyncCodes As New List(Of String)

    Public Sub New(Optional defaultVersion As String = "")
        InitializeComponent()
        TxtVersion.Text = defaultVersion
        '默认值：加密和三项子保护一起打开，第一次用的人打开就是这套
        ChkObfuscate.Checked = True
        ChkConstants.Checked = True
        ChkCtrlFlow.Checked = True
        ChkResources.Checked = True
        AddHandler ChkVersion.Change, AddressOf ChkVersion_Changed
        AddHandler ChkObfuscate.Change, AddressOf ChkObfuscate_Changed
        AddHandler ChkBuiltinSync.Change,
            Sub(Sender As Object, User As Boolean) TxtBuiltinSync.IsEnabled = ChkBuiltinSync.Checked
        AddHandler BtnOk.Click, AddressOf BtnOk_Click
        AddHandler BtnCancel.Click, AddressOf BtnCancel_Click
        '改了输入就把上一次的错误提示撤掉，否则红字一直挂着像没生效
        AddHandler TxtVersion.TextChanged,
            Sub(Sender As Object, E As System.Windows.Controls.TextChangedEventArgs) TxtError.Visibility = System.Windows.Visibility.Collapsed
        AddHandler TxtBuiltinSync.TextChanged,
            Sub(Sender As Object, E As System.Windows.Controls.TextChangedEventArgs) TxtError.Visibility = System.Windows.Visibility.Collapsed
        AddHandler ChkVersion.Change,
            Sub(Sender As Object, User As Boolean) TxtError.Visibility = System.Windows.Visibility.Collapsed
        AddHandler ChkObfuscate.Change,
            Sub(Sender As Object, User As Boolean) TxtError.Visibility = System.Windows.Visibility.Collapsed
        '确保窗口显示时抢到输入焦点
        AddHandler Me.Loaded,
            Sub()
                Try
                    Activate()
                    Focus()
                Catch
                End Try
            End Sub

        LoadSavedOptions()
        '程序设的勾选不会触发 Change 事件（那时控件还没 Loaded），这里手动把联动状态同步一次，
        '否则会出现「勾着加密、下面几项却是灰的，点不动」的假象
        SyncOptionState()
    End Sub

    '按当前的勾选状态同步「子项是否可用」
    Private Sub SyncOptionState()
        TxtVersion.IsEnabled = ChkVersion.Checked
        PanObf.IsEnabled = ChkObfuscate.Checked
        TxtBuiltinSync.IsEnabled = ChkBuiltinSync.Checked
    End Sub

    '记住上次勾了什么，下次打开直接沿用，省得每次重选
    Private Shared Function GetOptionsIni() As String
        Dim Base As String = ""
        Try
            Base = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
        Catch
        End Try
        If String.IsNullOrWhiteSpace(Base) Then Base = IO.Path.GetTempPath()
        Return IO.Path.Combine(Base, "PCL", "SignOptions.ini")
    End Function

    Private Sub LoadSavedOptions()
        Try
            Dim Ini As String = GetOptionsIni()
            If Not IO.File.Exists(Ini) Then Return
            '版本号输入框不恢复，它每次按目标 exe 的实际版本预填，记旧的会填错
            ChkVersion.Checked = ReadIni(Ini, "Version", "0") = "1"
            ChkObfuscate.Checked = ReadIni(Ini, "Obfuscate", "1") = "1"
            ChkConstants.Checked = ReadIni(Ini, "Constants", "1") = "1"
            ChkCtrlFlow.Checked = ReadIni(Ini, "CtrlFlow", "1") = "1"
            ChkResources.Checked = ReadIni(Ini, "Resources", "1") = "1"
            ChkAntiDebug.Checked = ReadIni(Ini, "AntiDebug", "0") = "1"
            ChkAntiTamper.Checked = ReadIni(Ini, "AntiTamper", "0") = "1"
            ChkExportHash.Checked = ReadIni(Ini, "ExportHash", "0") = "1"
            '内置同步码本身也记下来：签同一个启动器要反复填同样的码，记着省事
            Dim SavedSync As String = ReadIni(Ini, "BuiltinSync", "")
            If SavedSync <> "" Then
                TxtBuiltinSync.Text = String.Join(vbCrLf, SavedSync.Split("|"c, StringSplitOptions.RemoveEmptyEntries))
                ChkBuiltinSync.Checked = True
            Else
                ChkBuiltinSync.Checked = ReadIni(Ini, "BuiltinSyncOn", "0") = "1"
            End If
        Catch ex As Exception
            Logger.Warn(ex, "读取签名选项失败")
        End Try
    End Sub

    Private Sub SaveOptions()
        Try
            Dim Ini As String = GetOptionsIni()
            WriteIni(Ini, "Version", If(ChkVersion.Checked, "1", "0"))
            WriteIni(Ini, "Obfuscate", If(ChkObfuscate.Checked, "1", "0"))
            WriteIni(Ini, "Constants", If(ChkConstants.Checked, "1", "0"))
            WriteIni(Ini, "CtrlFlow", If(ChkCtrlFlow.Checked, "1", "0"))
            WriteIni(Ini, "Resources", If(ChkResources.Checked, "1", "0"))
            WriteIni(Ini, "AntiDebug", If(ChkAntiDebug.Checked, "1", "0"))
            WriteIni(Ini, "AntiTamper", If(ChkAntiTamper.Checked, "1", "0"))
            WriteIni(Ini, "ExportHash", If(ChkExportHash.Checked, "1", "0"))
            WriteIni(Ini, "BuiltinSyncOn", If(ChkBuiltinSync.Checked, "1", "0"))
            WriteIni(Ini, "BuiltinSync", If(TxtBuiltinSync.Text, "").Trim())
        Catch ex As Exception
            Logger.Warn(ex, "保存签名选项失败")
        End Try
    End Sub

    Private Sub PanBack_MouseLeftButtonDown(sender As Object, e As MouseButtonEventArgs)
        '只有点在窗口底色本身才拖动。控件上的按下如果也走到这里，DragMove 会把鼠标捕获到窗口、
        '进入拖动循环，控件就收不到 MouseUp，整个窗口的点击都会失效
        If Not ReferenceEquals(e.OriginalSource, sender) Then Return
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
        BuiltinSyncCodes.Clear()
        If ChkBuiltinSync.Checked Then
            '一行一个码；逗号、分号、空格也当分隔符，免得手抄成一长串还非得换行
            Dim Parts As String() = If(TxtBuiltinSync.Text, "").Split(
                New Char() {ChrW(10), ChrW(13), ","c, ";"c, " "c, ChrW(9)}, StringSplitOptions.RemoveEmptyEntries)
            For Each Part As String In Parts
                Dim Code As String = Part.Trim()
                If Code = "" Then Continue For
                If Code.Length > 256 Then
                    ShowError("有一个内置同步码太长了，单个最多 256 个字符。")
                    Return
                End If
                If Not BuiltinSyncCodes.Contains(Code) Then BuiltinSyncCodes.Add(Code)
            Next
            If BuiltinSyncCodes.Count = 0 Then
                ShowError("勾了内置同步码，但输入框是空的。")
                Return
            End If
        End If
        If Obfuscate AndAlso Not (ObfConstants OrElse ObfCtrlFlow OrElse ObfResources OrElse ObfAntiDebug) Then
            ShowError("勾了加密，但一项都没选，至少要选一项。")
            Return
        End If
        SaveOptions()
        DialogResult = True
    End Sub

    Private Sub BtnCancel_Click(sender As Object, e As MouseButtonEventArgs)
        DialogResult = False
    End Sub

End Class
