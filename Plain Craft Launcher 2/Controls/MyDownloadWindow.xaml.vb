Imports System.IO
Imports System.Net.Http
Imports System.Threading
Imports System.Threading.Tasks

''' <summary>
''' 启动器自身更新包的小下载窗，带进度与取消。
''' 用法：New MyDownloadWindow(直链, 文件名, 文件大小) 后 ShowDialog()，
''' 返回 True 表示下载完成，路径见 SavedFilePath；返回 False 时看 Canceled / LastError。
''' </summary>
Public Class MyDownloadWindow

    Private ReadOnly CancelSource As New CancellationTokenSource()
    Private ReadOnly DownloadUrl As String
    Private ReadOnly TargetName As String
    Private ReadOnly ExpectedSize As Long
    Private _savedPath As String = ""
    Private _lastError As String = ""
    Private _canceled As Boolean = False
    Private _done As Boolean = False
    Private _closed As Boolean = False
    Private _lastReportTick As Integer

    Public ReadOnly Property SavedFilePath As String
        Get
            Return _savedPath
        End Get
    End Property

    Public ReadOnly Property LastError As String
        Get
            Return _lastError
        End Get
    End Property

    Public ReadOnly Property Canceled As Boolean
        Get
            Return _canceled
        End Get
    End Property

    Public Sub New(url As String, fileName As String, Optional expectedSize As Long = 0)
        InitializeComponent()
        DownloadUrl = url
        TargetName = ModIotaSync.SafeUpdateFileName(fileName)
        ExpectedSize = expectedSize
        LabTitle.Text = "正在下载 " & TargetName
        If expectedSize > 0 Then LabState.Text = "准备下载（共 " & ModIotaSync.FormatIotaSize(expectedSize) & "）" Else LabState.Text = "正在连接…"
        AddHandler BtnCancel.Click, AddressOf BtnCancel_Click
        AddHandler Loaded, AddressOf Window_Loaded
        AddHandler Closing, AddressOf Window_Closing
    End Sub

    Private Sub PanBack_MouseLeftButtonDown(sender As Object, e As MouseButtonEventArgs)
        '只有点在窗口底色本身才拖动，否则 DragMove 会捕获鼠标，里面的按钮收不到 MouseUp
        If Not ReferenceEquals(e.OriginalSource, sender) Then Return
        Try
            DragMove()
        Catch
        End Try
    End Sub

    Private Sub Window_Closing(sender As Object, e As ComponentModel.CancelEventArgs)
        _closed = True
        If Not _done Then
            '窗口被关掉时停掉后台下载，避免下载线程继续往临时文件里写
            Try
                CancelSource.Cancel()
            Catch
            End Try
        End If
    End Sub

    Private Sub Window_Loaded(sender As Object, e As RoutedEventArgs)
        RemoveHandler Loaded, AddressOf Window_Loaded
        StartDownload()
    End Sub

    Private Sub BtnCancel_Click(sender As Object, e As MouseButtonEventArgs)
        If _done Then
            Close()
            Return
        End If
        Try
            CancelSource.Cancel()
        Catch
        End Try
        LabState.Text = "正在取消…"
        BtnCancel.IsEnabled = False
    End Sub

    Private Sub StartDownload()
        Dim token = CancelSource.Token
        Task.Run(Sub()
                     Dim folder = ModIotaSync.GetUpdateDownloadFolder()
                     Dim target = IO.Path.Combine(folder, TargetName)
                     Dim temp = target & ".downloading"
                     Try
                         IO.Directory.CreateDirectory(folder)
                         Dim lastError As Exception = Nothing
                         For attempt = 1 To 3
                             token.ThrowIfCancellationRequested()
                             Try
                                 DownloadOnce(temp, token)
                                 lastError = Nothing
                                 Exit For
                             Catch ex As OperationCanceledException
                                 Throw
                             Catch ex As Exception
                                 lastError = ex
                                 Logger.Warn(ex, $"下载启动器更新第 {attempt} 次失败")
                                 If attempt < 3 Then
                                     Thread.Sleep(1200)
                                     ReportProgress(0, 0, "第 " & (attempt + 1) & " 次重试…")
                                 End If
                             End Try
                         Next
                         If lastError IsNot Nothing Then Throw lastError
                         IO.Directory.CreateDirectory(folder)
                         If IO.File.Exists(target) Then IO.File.Delete(target)
                         IO.File.Move(temp, target)
                         _savedPath = target
                         RunInUi(Sub()
                                     If _closed Then Return
                                     _done = True
                                     BarProgress.IsIndeterminate = False
                                     BarProgress.Value = 100
                                     LabState.Text = "下载完成，已保存到：" & target
                                     BtnCancel.Text = "关闭"
                                     DialogResult = True
                                 End Sub)
                     Catch ex As OperationCanceledException
                         CleanTemp(temp)
                         RunInUi(Sub()
                                     If _closed Then Return
                                     _canceled = True
                                     _done = True
                                     LabState.Text = "已取消下载"
                                     BtnCancel.Text = "关闭"
                                     BtnCancel.IsEnabled = True
                                 End Sub)
                     Catch ex As Exception
                         Logger.Warn(ex, "下载启动器更新失败")
                         CleanTemp(temp)
                         RunInUi(Sub()
                                     If _closed Then Return
                                     _lastError = ex.Message
                                     _done = True
                                     BarProgress.IsIndeterminate = False
                                     LabState.Text = "下载失败：" & ex.Message & vbCrLf & "可以点「关闭」后前往 GitHub 手动下载。"
                                     BtnCancel.Text = "关闭"
                                     BtnCancel.IsEnabled = True
                                 End Sub)
                     End Try
                 End Sub)
    End Sub

    Private Sub DownloadOnce(temp As String, token As CancellationToken)
        Using client As New HttpClient()
            client.Timeout = TimeSpan.FromMinutes(20)
            client.DefaultRequestHeaders.UserAgent.ParseAdd("PCL-OS/" & ModIotaSync.IotaLauncherVersion)
            Using response = client.GetAsync(DownloadUrl, HttpCompletionOption.ResponseHeadersRead, token).Result
                response.EnsureSuccessStatusCode()
                Dim total As Long = If(ExpectedSize > 0, ExpectedSize, 0)
                If total <= 0 Then
                    Dim length = response.Content.Headers.ContentLength
                    If length IsNot Nothing Then total = length.Value
                End If
                Using input = response.Content.ReadAsStreamAsync().Result
                    Using output As New IO.FileStream(temp, IO.FileMode.Create, IO.FileAccess.Write, IO.FileShare.None)
                        Dim buffer(65535) As Byte
                        Dim received As Long = 0
                        ReportProgress(0, total, "开始下载…")
                        Do
                            token.ThrowIfCancellationRequested()
                            Dim read = input.Read(buffer, 0, buffer.Length)
                            If read <= 0 Then Exit Do
                            output.Write(buffer, 0, read)
                            received += read
                            ReportProgress(received, total, Nothing)
                        Loop
                    End Using
                End Using
            End Using
        End Using
    End Sub

    Private Sub ReportProgress(received As Long, total As Long, textOverride As String)
        '每 64KB 就刷一次 UI 会把消息队列塞满，节流到 120ms 一次
        If textOverride Is Nothing Then
            Dim now = Environment.TickCount
            If now - _lastReportTick < 120 AndAlso received > 0 Then Return
            _lastReportTick = now
        End If
        RunInUi(Sub()
                    If _closed Then Return
                    If textOverride IsNot Nothing Then
                        LabState.Text = textOverride
                        BarProgress.IsIndeterminate = True
                    ElseIf total > 0 Then
                        Dim percent = Math.Min(100.0, received * 100.0 / total)
                        BarProgress.IsIndeterminate = False
                        BarProgress.Value = percent
                        LabState.Text = ModIotaSync.FormatIotaSize(received) & " / " & ModIotaSync.FormatIotaSize(total) &
                                        "（" & percent.ToString("0") & "%）"
                    Else
                        BarProgress.IsIndeterminate = True
                        LabState.Text = "已下载 " & ModIotaSync.FormatIotaSize(received)
                    End If
                End Sub)
    End Sub

    Private Sub CleanTemp(temp As String)
        Try
            If IO.File.Exists(temp) Then IO.File.Delete(temp)
        Catch ex As Exception
            Logger.Warn(ex, "清理启动器更新临时文件失败")
        End Try
    End Sub

End Class
