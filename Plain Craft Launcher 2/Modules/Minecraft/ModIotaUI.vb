Imports System.Collections.Generic
Imports System.Linq
Imports System.Text
Imports Newtonsoft.Json.Linq

''' <summary>
''' 同步页各子页面（同步源 / 同步概览 / 同步与差异 / 可选内容与忽略规则）共享的状态与刷新逻辑。
''' </summary>
Public Module ModIotaUI

#Region "状态"

    Public IotaSources As New List(Of JObject)
    Public IotaSelectedIndex As Integer = -1
    Public IotaPlan As IotaSyncPlan
    Public IotaManifest As JObject
    Public IotaSyncRunning As Boolean
    Public IotaRefreshing As Boolean

    ''' <summary>
    ''' 重新读取同步源并刷新所有已创建的子页面。
    ''' </summary>
    Public Sub IotaRefreshAll()
        IotaSources = LoadSources().OfType(Of JObject)().ToList()
        If IotaSources.Count = 0 Then
            IotaSelectedIndex = -1
        Else
            If IotaSelectedIndex >= IotaSources.Count Then IotaSelectedIndex = IotaSources.Count - 1
            If IotaSelectedIndex < 0 Then IotaSelectedIndex = 0
        End If
        If FrmIota IsNot Nothing Then FrmIota.RenderSources()
        IotaRefreshOverview()
        IotaRenderPlan()
        IotaRefreshOptional()
        IotaRefreshIgnoreRules()
        IotaLoadManifestAsync()
    End Sub

#End Region

#Region "同步概览"

    Public Sub IotaRefreshOverview()
        If FrmIotaOverview Is Nothing Then Return
        If IotaSelectedIndex < 0 OrElse IotaSelectedIndex >= IotaSources.Count Then
            FrmIotaOverview.LabOverviewSources.Text = "尚未添加"
            FrmIotaOverview.LabOverviewCurrent.Text = "—"
            FrmIotaOverview.LabOverviewRelease.Text = "—"
            FrmIotaOverview.LabOverviewStatus.Text = "—"
            Return
        End If
        Dim source = IotaSources(IotaSelectedIndex)
        FrmIotaOverview.LabOverviewSources.Text = If(source("instanceName")?.ToString(), "未命名实例")
        Dim path = ""
        Try
            path = ResolveInstancePath(source)
        Catch ex As Exception
            Logger.Warn(ex, "解析同步源实例目录失败")
        End Try
        FrmIotaOverview.LabOverviewCurrent.Text = If(path = "", "未绑定实例目录", path)
        FrmIotaOverview.LabOverviewRelease.Text = If(IotaPlan IsNot Nothing, If(IotaPlan.ReleaseId, "—"),
                                                      If(source("lastReleaseId")?.ToString(), "—"))
        FrmIotaOverview.LabOverviewStatus.Text = If(source("lastStatus")?.ToString(), "尚未同步")
    End Sub

    Public Sub IotaLoadManifestAsync()
        IotaManifest = Nothing
        IotaRefreshOptional()
        If IotaSelectedIndex < 0 OrElse IotaSelectedIndex >= IotaSources.Count Then Return
        Dim source = IotaSources(IotaSelectedIndex)
        RunInThread(Sub()
                        Try
                            Dim manifest = GetSourceManifest(source)
                            RunInUi(Sub()
                                        If IotaSelectedIndex < 0 OrElse IotaSelectedIndex >= IotaSources.Count Then Return
                                        If Not SourceMatches(IotaSources(IotaSelectedIndex), source) Then Return
                                        IotaManifest = manifest
                                        If IotaPlan Is Nothing AndAlso FrmIotaOverview IsNot Nothing Then
                                            FrmIotaOverview.LabOverviewRelease.Text = If(manifest("releaseId")?.ToString(), "—")
                                        End If
                                        IotaRefreshOptional()
                                    End Sub)
                        Catch ex As Exception
                            Logger.Warn(ex, "加载同步源清单失败")
                        End Try
                    End Sub)
    End Sub

    Public Sub IotaTestConnection()
        If IotaSelectedIndex < 0 OrElse IotaSelectedIndex >= IotaSources.Count Then
            MyMsgBox("请先添加同步源。")
            Return
        End If
        Dim source = IotaSources(IotaSelectedIndex)
        Hint("正在检测连接……", HintType.Blue)
        RunInThread(Sub()
                        Dim result = TestSourceConnection(source)
                        RunInUi(Sub()
                                    If result.Ok Then
                                        Hint($"连接正常：{result.Latency} ms", HintType.Green)
                                        If FrmIotaOverview IsNot Nothing Then
                                            FrmIotaOverview.LabOverviewStatus.Text = $"连接正常（{result.Latency} ms）"
                                        End If
                                    Else
                                        MyMsgBox("连接失败：" & result.Message, "连接检测", IsWarn:=True)
                                    End If
                                End Sub)
                    End Sub)
    End Sub

    Public Sub IotaExportDiagnostic()
        If IotaSelectedIndex < 0 OrElse IotaSelectedIndex >= IotaSources.Count Then
            MyMsgBox("请先添加同步源。")
            Return
        End If
        Dim source = IotaSources(IotaSelectedIndex)
        Dim plan = IotaPlan
        Hint("正在生成诊断报告……", HintType.Blue)
        RunInThread(Sub()
                        Try
                            Dim text = BuildDiagnosticReport(source, plan)
                            Dim path = Paths.Base & "PCL\IotaDiagnostic-" & Date.Now.ToString("yyyyMMdd-HHmmss") & ".txt"
                            IO.Directory.CreateDirectory(IO.Path.GetDirectoryName(path))
                            IO.File.WriteAllText(path, text, Encoding.UTF8)
                            RunInUi(Sub()
                                        Hint("诊断报告已保存。", HintType.Green)
                                        OpenExplorer(path)
                                    End Sub)
                        Catch ex As Exception
                            RunInUi(Sub()
                                        MyMsgBox("生成诊断报告失败：" & ex.Message, "诊断", IsWarn:=True)
                                    End Sub)
                        End Try
                    End Sub)
    End Sub

#End Region

#Region "差异与同步"

    Public Sub IotaScan()
        If IotaSelectedIndex < 0 OrElse IotaSelectedIndex >= IotaSources.Count Then
            MyMsgBox("请先添加同步源。")
            Return
        End If
        If IotaSyncRunning Then Return
        Dim index = IotaSelectedIndex
        If FrmIotaPlan IsNot Nothing Then
            FrmIotaPlan.LabPlanSummary.Text = "正在扫描本地差异……"
            FrmIotaPlan.PanPlan.Children.Clear()
        End If
        RunInThread(Sub()
                        Try
                            Dim plan = BuildSyncPlan(index)
                            RunInUi(Sub()
                                        IotaPlan = plan
                                        IotaRenderPlan()
                                        IotaRefreshOverview()
                                    End Sub)
                        Catch ex As Exception
                            RunInUi(Sub()
                                        If FrmIotaPlan IsNot Nothing Then
                                            FrmIotaPlan.LabPlanSummary.Text = "查询差异失败：" & ex.Message
                                        End If
                                        Hint("差异扫描失败：" & ex.Message, HintType.Red)
                                    End Sub)
                        End Try
                    End Sub)
    End Sub

    Public Sub IotaRenderPlan()
        If FrmIotaPlan Is Nothing Then Return
        FrmIotaPlan.PanPlan.Children.Clear()
        If IotaPlan Is Nothing Then
            If IotaSelectedIndex >= 0 Then
                FrmIotaPlan.LabPlanSummary.Text = "尚未扫描。点「扫描差异」后可以预览本次会新增、更新与删除的文件。"
            Else
                FrmIotaPlan.LabPlanSummary.Text = "请先添加同步源。"
            End If
            FrmIotaPlan.BarProgress.Value = 0
            FrmIotaPlan.LabProgress.Text = ""
            Return
        End If
        FrmIotaPlan.LabPlanSummary.Text = SyncPlanSummary(IotaPlan) & $" · 需要下载 {FormatIotaSize(IotaPlan.PendingBytes)}"
        If IotaPlan.Items.Count = 0 Then
            AddIotaTextLine(FrmIotaPlan.PanPlan, "客户端已是最新版本。")
            Return
        End If
        For Each item In IotaPlan.Items
            Dim prefix As String
            Select Case item.Kind
                Case IotaPlanKind.Added : prefix = "新增"
                Case IotaPlanKind.Updated : prefix = "更新"
                Case IotaPlanKind.Deleted : prefix = "删除"
                Case IotaPlanKind.Conflict : prefix = If(item.UseServer, "冲突→服务端", "冲突→本地")
                Case Else : prefix = "保留"
            End Select
            AddIotaTextLine(FrmIotaPlan.PanPlan, $"[{prefix}] {item.Path}    {item.Reason}", 0.85, 12)
        Next
    End Sub

    Public Sub IotaSetConflictMode(UseServer As Boolean)
        If IotaPlan Is Nothing Then
            MyMsgBox("请先扫描差异。")
            Return
        End If
        For Each item In IotaPlan.Conflicts
            item.UseServer = UseServer
        Next
        IotaRenderPlan()
    End Sub

    Public Sub IotaSyncNow()
        If IotaSyncRunning Then Return
        If IotaPlan Is Nothing Then
            MyMsgBox("请先扫描差异。")
            Return
        End If
        If Not IotaPlan.HasChange Then
            Hint("客户端已是最新版本。", HintType.Green)
            Return
        End If
        Dim message = $"即将处理 {IotaPlan.Pending.Count + IotaPlan.DeletedFiles.Count} 个文件，" &
                      $"下载 {FormatIotaSize(IotaPlan.PendingBytes)}。" & vbCrLf &
                      "玩家自行添加的文件不会被删除，同步只按服务器清单增删改。"
        If MyMsgBox(message, "确认同步", "确认同步", "取消") <> 1 Then Return
        IotaStartSync()
    End Sub

    ''' <summary>
    ''' 同步的忙碌状态：启动阶段的自动同步也会走这里，保证同步页的「取消同步」随时可点。
    ''' </summary>
    Public Sub IotaSetBusy(Busy As Boolean)
        IotaSyncRunning = Busy
        If FrmIotaPlan Is Nothing Then Return
        '可能从同步线程调用，界面操作必须回到 UI 线程
        RunInUi(Sub()
                    If FrmIotaPlan Is Nothing Then Return
                    FrmIotaPlan.BtnSync.IsEnabled = Not Busy
                    FrmIotaPlan.BtnScan.IsEnabled = Not Busy
                    FrmIotaPlan.BtnCancel.IsEnabled = Busy
                End Sub)
    End Sub

    Public Sub IotaStartSync()
        IotaSetBusy(True)
        If FrmIotaPlan IsNot Nothing Then
            FrmIotaPlan.BarProgress.Value = 0
            FrmIotaPlan.LabProgress.Text = "正在准备同步……"
        End If
        Dim plan = IotaPlan
        RunInThread(Sub()
                        Try
                            Dim count = ExecuteSync(plan, True)
                            RunInUi(Sub()
                                        IotaFinishSync()
                                        Hint($"同步完成，共处理 {count} 个文件。", HintType.Green)
                                        IotaRefreshAll()
                                        IotaScan()
                                    End Sub)
                        Catch ex As OperationCanceledException
                            RunInUi(Sub()
                                        IotaFinishSync()
                                        If FrmIotaPlan IsNot Nothing Then FrmIotaPlan.LabProgress.Text = "同步任务已取消，可稍后重试并续传。"
                                        Hint("同步任务已取消。", HintType.Blue)
                                        IotaRefreshAll()
                                    End Sub)
                        Catch ex As Exception
                            RunInUi(Sub()
                                        IotaFinishSync()
                                        MyMsgBox("同步失败：" & ex.Message, "同步失败", IsWarn:=True)
                                        IotaRefreshAll()
                                    End Sub)
                        End Try
                    End Sub)
    End Sub

    Public Sub IotaFinishSync()
        IotaSetBusy(False)
    End Sub

    Public Sub IotaShowProgress(e As IotaSyncProgressEventArgs)
        If FrmIotaPlan Is Nothing Then Return
        If e.Total <= 0 Then Return
        FrmIotaPlan.BarProgress.Value = Math.Min(100, e.Current / e.Total * 100)
        FrmIotaPlan.LabProgress.Text = $"正在下载 {e.Current}/{e.Total}：{e.File} · " &
                                       $"{FormatIotaSize(e.BytesDone)} / {FormatIotaSize(e.BytesTotal)} · " &
                                       $"{FormatIotaSize(CLng(e.Speed))}/s"
    End Sub

#End Region

#Region "可选内容与忽略规则"

    Public Sub IotaRefreshOptional()
        If FrmIotaOptional Is Nothing Then Return
        FrmIotaOptional.PanOptional.Children.Clear()
        If IotaSelectedIndex < 0 OrElse IotaSelectedIndex >= IotaSources.Count Then Return
        If IotaManifest Is Nothing Then
            AddIotaTextLine(FrmIotaOptional.PanOptional, "正在读取可选内容……")
            Return
        End If
        Dim source = IotaSources(IotaSelectedIndex)
        Dim files = GetOptionalFiles(IotaManifest, source)
        If files.Count = 0 Then
            AddIotaTextLine(FrmIotaOptional.PanOptional, "该服务器没有可选内容。")
            Return
        End If
        Dim optionalSel = GetOptionalSelections(source)
        For Each file In files
            Dim relative = file("path").ToString().Replace("\"c, "/"c)
            Dim key = relative
            Dim item As New MyListItem With {
                .Title = relative,
                .Type = MyListItem.CheckType.CheckBox,
                .Height = 34,
                .FontSize = 13,
                .Checked = (optionalSel(key) Is Nothing OrElse CBool(optionalSel(key)))}
            AddHandler item.Changed, Sub(sender As Object, e As RouteEventArgs)
                                          If IotaRefreshing Then Return
                                          optionalSel(key) = item.Checked
                                          SaveOptionalSelections(source, optionalSel)
                                          IotaPlan = Nothing
                                          IotaRenderPlan()
                                      End Sub
            FrmIotaOptional.PanOptional.Children.Add(item)
        Next
    End Sub

    Public Sub IotaSetAllOptional(value As Boolean)
        If FrmIotaOptional Is Nothing Then Return
        If IotaSelectedIndex < 0 OrElse IotaSelectedIndex >= IotaSources.Count Then Return
        Dim source = IotaSources(IotaSelectedIndex)
        Dim optionalSel = GetOptionalSelections(source)
        IotaRefreshing = True
        Try
            For Each item In FrmIotaOptional.PanOptional.Children.OfType(Of MyListItem)()
                item.Checked = value
                optionalSel(item.Title) = value
            Next
        Finally
            IotaRefreshing = False
        End Try
        SaveOptionalSelections(source, optionalSel)
        IotaPlan = Nothing
        IotaRenderPlan()
    End Sub

    Public Sub IotaRefreshIgnoreRules()
        If FrmIotaOptional Is Nothing Then Return
        FrmIotaOptional.PanIgnore.Children.Clear()
        If IotaSelectedIndex < 0 OrElse IotaSelectedIndex >= IotaSources.Count Then Return
        Dim source = IotaSources(IotaSelectedIndex)
        Dim rules = GetIgnoredRules(source)
        If rules.Count = 0 Then
            AddIotaTextLine(FrmIotaOptional.PanIgnore, "没有忽略规则。")
            Return
        End If
        For Each rule In rules
            Dim key = rule
            Dim row As New Grid With {.Margin = New Thickness(0, 2, 0, 2)}
            row.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star)})
            row.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})
            Dim text As New TextBlock With {
                .Text = rule, .VerticalAlignment = VerticalAlignment.Center,
                .TextTrimming = TextTrimming.CharacterEllipsis}
            Grid.SetColumn(text, 0)
            Dim button As New MyButton With {.Text = "移除", .MinWidth = 70, .Height = 26}
            Grid.SetColumn(button, 1)
            AddHandler button.Click, Sub(sender As Object, e As MouseButtonEventArgs)
                                          Dim list = GetIgnoredRules(source)
                                          list.RemoveAll(Function(x) String.Equals(x, key, StringComparison.OrdinalIgnoreCase))
                                          SaveIgnoredSelections(source, list)
                                          IotaPlan = Nothing
                                          IotaRefreshIgnoreRules()
                                          IotaRenderPlan()
                                      End Sub
            row.Children.Add(text)
            row.Children.Add(button)
            FrmIotaOptional.PanIgnore.Children.Add(row)
        Next
    End Sub

    Public Sub IotaAddIgnoreRule()
        If IotaSelectedIndex < 0 OrElse IotaSelectedIndex >= IotaSources.Count Then
            MyMsgBox("请先添加同步源。")
            Return
        End If
        Dim rule = MyMsgBoxInput("添加忽略规则",
                                 "支持精确路径、目录（以 / 结尾）与通配符，例如 config/ 或 mods/*.jar。",
                                 "", Nothing, "config/")
        If String.IsNullOrWhiteSpace(rule) Then Return
        Dim source = IotaSources(IotaSelectedIndex)
        Dim rules = GetIgnoredRules(source)
        rules.Add(rule.Trim())
        SaveIgnoredSelections(source, rules)
        IotaPlan = Nothing
        IotaRefreshIgnoreRules()
        IotaRenderPlan()
    End Sub

#End Region

#Region "工具"

    Public Function IotaSourceInfoText(source As JObject) As String
        Dim parts As New List(Of String)
        parts.Add("实例 #" & If(source("instanceId")?.ToString(), "?"))
        If source("builtin") IsNot Nothing AndAlso CBool(source("builtin")) Then parts.Add("来自启动器内置")
        Dim path = ""
        Try
            path = ResolveInstancePath(source)
        Catch ex As Exception
            Logger.Warn(ex, "解析同步源实例目录失败")
        End Try
        parts.Add(If(path = "", "未绑定实例目录", path))
        Dim status = If(source("lastStatus")?.ToString(), "")
        If status <> "" Then parts.Add(status)
        Return String.Join("  ·  ", parts)
    End Function

    Public Sub AddIotaTextLine(panel As StackPanel, text As String,
                               Optional opacity As Double = 0.9, Optional fontSize As Double = 13)
        panel.Children.Add(New TextBlock With {
            .Text = text,
            .TextWrapping = TextWrapping.Wrap,
            .FontSize = fontSize,
            .Opacity = opacity,
            .Margin = New Thickness(0, 2, 0, 2)})
    End Sub

#End Region

End Module