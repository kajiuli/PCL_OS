Imports System.Collections.Generic
Imports System.Linq
Imports System.Text
Imports System.Windows.Input
Imports Newtonsoft.Json.Linq

''' <summary>
''' 设置 → 同步：同步源管理、差异预览、手动同步、可选内容、忽略规则、恢复点与诊断。
''' </summary>
Public Class PageSetupIota

    Private Sources As New List(Of JObject)
    Private SelectedIndex As Integer = -1
    Private CurrentPlan As IotaSyncPlan
    Private CurrentManifest As JObject
    Private SyncRunning As Boolean
    Private IsRefreshing As Boolean
    Private IsProgressBound As Boolean

#Region "加载与刷新"

    Private Sub PageSetupIota_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        PanBack.ScrollToHome()
        If Not IsProgressBound Then
            IsProgressBound = True
            AddHandler IotaSyncProgressChanged, AddressOf OnSyncProgressChanged
        End If
        RefreshSources()
    End Sub

    Private Sub PageSetupIota_Unloaded(sender As Object, e As RoutedEventArgs) Handles Me.Unloaded
        If IsProgressBound Then
            RemoveHandler IotaSyncProgressChanged, AddressOf OnSyncProgressChanged
            IsProgressBound = False
        End If
    End Sub

    Public Sub RefreshSources()
        IsRefreshing = True
        Try
            Sources = LoadSources().OfType(Of JObject)().ToList()
            If Sources.Count = 0 Then
                SelectedIndex = -1
            Else
                If SelectedIndex >= Sources.Count Then SelectedIndex = Sources.Count - 1
                If SelectedIndex < 0 Then SelectedIndex = 0
            End If
            PanSources.Children.Clear()
            For i = 0 To Sources.Count - 1
                Dim index = i
                Dim item As New MyListItem With {
                    .Title = If(Sources(i)("instanceName")?.ToString(), "未命名实例"),
                    .Info = SourceInfoText(Sources(i)),
                    .Type = MyListItem.CheckType.RadioBox,
                    .Height = 44,
                    .FontSize = 13,
                    .Tag = index}
                If index = SelectedIndex Then item.SetChecked(True, False, False)
                AddHandler item.Check, Sub(sender As Object, e As RouteEventArgs)
                                           If IsRefreshing Then Return
                                           SelectedIndex = index
                                           CurrentPlan = Nothing
                                           CurrentManifest = Nothing
                                           RefreshOverview()
                                           RenderPlan()
                                           RefreshIgnoreRules()
                                           RefreshRecords()
                                           LoadManifestAsync()
                                       End Sub
                PanSources.Children.Add(item)
            Next
            If Sources.Count = 0 Then AddTextLine(PanSources, "尚未添加同步源。")
            RefreshOverview()
            RenderPlan()
            RefreshIgnoreRules()
            RefreshRecords()
            LoadManifestAsync()
        Finally
            IsRefreshing = False
        End Try
    End Sub

    Private Sub LoadManifestAsync()
        CurrentManifest = Nothing
        RefreshOptional()
        If SelectedIndex < 0 OrElse SelectedIndex >= Sources.Count Then Return
        Dim source = Sources(SelectedIndex)
        RunInThread(Sub()
                        Try
                            Dim manifest = GetSourceManifest(source)
                            RunInUi(Sub()
                                        If SelectedIndex < 0 OrElse SelectedIndex >= Sources.Count Then Return
                                        If Not SourceMatches(Sources(SelectedIndex), source) Then Return
                                        CurrentManifest = manifest
                                        If CurrentPlan Is Nothing Then
                                            LabOverviewRelease.Text = If(manifest("releaseId")?.ToString(), "—")
                                        End If
                                        RefreshOptional()
                                    End Sub)
                        Catch ex As Exception
                            Logger.Warn(ex, "加载同步源清单失败")
                        End Try
                    End Sub)
    End Sub

    Private Sub RefreshOverview()
        If SelectedIndex < 0 OrElse SelectedIndex >= Sources.Count Then
            LabOverviewSources.Text = "尚未添加"
            LabOverviewCurrent.Text = "—"
            LabOverviewRelease.Text = "—"
            LabOverviewStatus.Text = "—"
            Return
        End If
        Dim source = Sources(SelectedIndex)
        LabOverviewSources.Text = If(source("instanceName")?.ToString(), "未命名实例")
        Dim path = ""
        Try
            path = ResolveInstancePath(source)
        Catch ex As Exception
            Logger.Warn(ex, "解析同步源实例目录失败")
        End Try
        LabOverviewCurrent.Text = If(path = "", "未绑定实例目录", path)
        LabOverviewRelease.Text = If(CurrentPlan IsNot Nothing, If(CurrentPlan.ReleaseId, "—"),
                                      If(source("lastReleaseId")?.ToString(), "—"))
        LabOverviewStatus.Text = If(source("lastStatus")?.ToString(), "尚未同步")
    End Sub

#End Region

#Region "同步源操作"

    Private Sub BtnAdd_Click() Handles BtnAdd.Click
        AddSourceInteractive()
        Sources = LoadSources().OfType(Of JObject)().ToList()
        SelectedIndex = Sources.Count - 1
        CurrentPlan = Nothing
        CurrentManifest = Nothing
        RefreshSources()
    End Sub

    Private Sub BtnBind_Click() Handles BtnBind.Click
        If SelectedIndex < 0 OrElse SelectedIndex >= Sources.Count Then
            MyMsgBox("请先添加同步源。")
            Return
        End If
        BindSourcePath(Sources(SelectedIndex))
        CurrentPlan = Nothing
        RefreshSources()
    End Sub

    Private Sub BtnRemove_Click() Handles BtnRemove.Click
        If SelectedIndex < 0 OrElse SelectedIndex >= Sources.Count Then Return
        Dim name = If(Sources(SelectedIndex)("instanceName")?.ToString(), "该同步源")
        If MyMsgBox($"确定要移除同步源 {name} 吗？{vbCrLf}已经同步的游戏文件不会被删除。",
                    "移除同步源", "移除", "取消") <> 1 Then Return
        RemoveSource(SelectedIndex)
        SelectedIndex = -1
        CurrentPlan = Nothing
        CurrentManifest = Nothing
        RefreshSources()
    End Sub

    Private Sub BtnRefresh_Click() Handles BtnRefresh.Click
        ClearManifestCache()
        RefreshSources()
    End Sub

    Private Sub BtnTest_Click() Handles BtnTest.Click
        If SelectedIndex < 0 OrElse SelectedIndex >= Sources.Count Then
            MyMsgBox("请先添加同步源。")
            Return
        End If
        Dim source = Sources(SelectedIndex)
        Hint("正在检测连接……", HintType.Blue)
        RunInThread(Sub()
                        Dim result = TestSourceConnection(source)
                        RunInUi(Sub()
                                    If result.Ok Then
                                        Hint($"连接正常：{result.Latency} ms", HintType.Green)
                                        LabOverviewStatus.Text = $"连接正常（{result.Latency} ms）"
                                    Else
                                        MyMsgBox("连接失败：" & result.Message, "连接检测", IsWarn:=True)
                                    End If
                                End Sub)
                    End Sub)
    End Sub

    Private Sub BtnDiagnostic_Click() Handles BtnDiagnostic.Click
        If SelectedIndex < 0 OrElse SelectedIndex >= Sources.Count Then
            MyMsgBox("请先添加同步源。")
            Return
        End If
        Dim source = Sources(SelectedIndex)
        Dim plan = CurrentPlan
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

    Private Sub BtnScan_Click() Handles BtnScan.Click
        Scan()
    End Sub

    Private Sub Scan()
        If SelectedIndex < 0 OrElse SelectedIndex >= Sources.Count Then
            MyMsgBox("请先添加同步源。")
            Return
        End If
        If SyncRunning Then Return
        Dim index = SelectedIndex
        LabPlanSummary.Text = "正在扫描本地差异……"
        PanPlan.Children.Clear()
        RunInThread(Sub()
                        Try
                            Dim plan = BuildSyncPlan(index)
                            RunInUi(Sub()
                                        CurrentPlan = plan
                                        RenderPlan()
                                        RefreshOverview()
                                    End Sub)
                        Catch ex As Exception
                            RunInUi(Sub()
                                        LabPlanSummary.Text = "查询差异失败：" & ex.Message
                                        Hint("差异扫描失败：" & ex.Message, HintType.Red)
                                    End Sub)
                        End Try
                    End Sub)
    End Sub

    Private Sub RenderPlan()
        PanPlan.Children.Clear()
        If CurrentPlan Is Nothing Then
            If SelectedIndex >= 0 Then
                LabPlanSummary.Text = "尚未扫描。点「扫描差异」后可以预览本次会新增、更新与删除的文件。"
            Else
                LabPlanSummary.Text = "请先添加同步源。"
            End If
            BarProgress.Value = 0
            LabProgress.Text = ""
            Return
        End If
        LabPlanSummary.Text = SyncPlanSummary(CurrentPlan) & $" · 需要下载 {FormatIotaSize(CurrentPlan.PendingBytes)}"
        If CurrentPlan.Items.Count = 0 Then
            AddTextLine(PanPlan, "客户端已是最新版本。")
            Return
        End If
        For Each item In CurrentPlan.Items
            Dim prefix As String
            Select Case item.Kind
                Case IotaPlanKind.Added : prefix = "新增"
                Case IotaPlanKind.Updated : prefix = "更新"
                Case IotaPlanKind.Deleted : prefix = "删除"
                Case IotaPlanKind.Conflict : prefix = If(item.UseServer, "冲突→服务端", "冲突→本地")
                Case Else : prefix = "保留"
            End Select
            AddTextLine(PanPlan, $"[{prefix}] {item.Path}    {item.Reason}", 0.85, 12)
        Next
    End Sub

    Private Sub BtnConflictServer_Click() Handles BtnConflictServer.Click
        SetConflictMode(True)
    End Sub

    Private Sub BtnConflictLocal_Click() Handles BtnConflictLocal.Click
        SetConflictMode(False)
    End Sub

    Private Sub SetConflictMode(useServer As Boolean)
        If CurrentPlan Is Nothing Then
            MyMsgBox("请先扫描差异。")
            Return
        End If
        For Each item In CurrentPlan.Conflicts
            item.UseServer = useServer
        Next
        RenderPlan()
    End Sub

    Private Sub BtnSync_Click() Handles BtnSync.Click
        If SyncRunning Then Return
        If CurrentPlan Is Nothing Then
            MyMsgBox("请先扫描差异。")
            Return
        End If
        If Not CurrentPlan.HasChange Then
            Hint("客户端已是最新版本。", HintType.Green)
            Return
        End If
        Dim message = $"即将处理 {CurrentPlan.Pending.Count + CurrentPlan.DeletedFiles.Count} 个文件，" &
                      $"下载 {FormatIotaSize(CurrentPlan.PendingBytes)}。" & vbCrLf &
                      "同步前会自动创建恢复点，玩家自行添加的文件不会被删除。"
        If MyMsgBox(message, "确认同步", "确认同步", "取消") <> 1 Then Return
        StartSync()
    End Sub

    Private Sub StartSync()
        SyncRunning = True
        BtnSync.IsEnabled = False
        BtnScan.IsEnabled = False
        BtnCancel.IsEnabled = True
        BarProgress.Value = 0
        LabProgress.Text = "正在准备同步……"
        Dim plan = CurrentPlan
        RunInThread(Sub()
                        Try
                            Dim count = ExecuteSync(plan, True)
                            RunInUi(Sub()
                                        FinishSync()
                                        Hint($"同步完成，共处理 {count} 个文件。", HintType.Green)
                                        RefreshSources()
                                        Scan()
                                    End Sub)
                        Catch ex As OperationCanceledException
                            RunInUi(Sub()
                                        FinishSync()
                                        LabProgress.Text = "同步任务已取消，可稍后重试并续传。"
                                        Hint("同步任务已取消。", HintType.Blue)
                                        RefreshSources()
                                    End Sub)
                        Catch ex As Exception
                            RunInUi(Sub()
                                        FinishSync()
                                        MyMsgBox("同步失败：" & ex.Message, "同步失败", IsWarn:=True)
                                        RefreshSources()
                                    End Sub)
                        End Try
                    End Sub)
    End Sub

    Private Sub FinishSync()
        SyncRunning = False
        BtnSync.IsEnabled = True
        BtnScan.IsEnabled = True
        BtnCancel.IsEnabled = False
    End Sub

    Private Sub BtnCancel_Click() Handles BtnCancel.Click
        CancelIotaSync()
        LabProgress.Text = "正在取消……"
    End Sub

    Private Sub OnSyncProgressChanged(sender As Object, e As IotaSyncProgressEventArgs)
        RunInUi(Sub()
                    If e.Total <= 0 Then Return
                    BarProgress.Value = Math.Min(100, e.Current / e.Total * 100)
                    LabProgress.Text = $"正在下载 {e.Current}/{e.Total}：{e.File} · " &
                                       $"{FormatIotaSize(e.BytesDone)} / {FormatIotaSize(e.BytesTotal)} · " &
                                       $"{FormatIotaSize(CLng(e.Speed))}/s"
                End Sub)
    End Sub

#End Region

#Region "可选内容与忽略规则"

    Private Sub RefreshOptional()
        PanOptional.Children.Clear()
        If SelectedIndex < 0 OrElse SelectedIndex >= Sources.Count Then Return
        If CurrentManifest Is Nothing Then
            AddTextLine(PanOptional, "正在读取可选内容……")
            Return
        End If
        Dim source = Sources(SelectedIndex)
        Dim files = GetOptionalFiles(CurrentManifest, source)
        If files.Count = 0 Then
            AddTextLine(PanOptional, "该服务器没有可选内容。")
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
                                          If IsRefreshing Then Return
                                          optionalSel(key) = item.Checked
                                          SaveOptionalSelections(source, optionalSel)
                                          CurrentPlan = Nothing
                                          RenderPlan()
                                      End Sub
            PanOptional.Children.Add(item)
        Next
    End Sub

    Private Sub BtnOptionalAll_Click() Handles BtnOptionalAll.Click
        SetAllOptional(True)
    End Sub

    Private Sub BtnOptionalNone_Click() Handles BtnOptionalNone.Click
        SetAllOptional(False)
    End Sub

    Private Sub SetAllOptional(value As Boolean)
        If SelectedIndex < 0 OrElse SelectedIndex >= Sources.Count Then Return
        Dim source = Sources(SelectedIndex)
        Dim optionalSel = GetOptionalSelections(source)
        IsRefreshing = True
        Try
            For Each item In PanOptional.Children.OfType(Of MyListItem)()
                item.Checked = value
                optionalSel(item.Title) = value
            Next
        Finally
            IsRefreshing = False
        End Try
        SaveOptionalSelections(source, optionalSel)
        CurrentPlan = Nothing
        RenderPlan()
    End Sub

    Private Sub RefreshIgnoreRules()
        PanIgnore.Children.Clear()
        If SelectedIndex < 0 OrElse SelectedIndex >= Sources.Count Then Return
        Dim source = Sources(SelectedIndex)
        Dim rules = GetIgnoredRules(source)
        If rules.Count = 0 Then
            AddTextLine(PanIgnore, "没有忽略规则。")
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
            Dim button As New MyButton With {.Text = "移除", .MinWidth = 70, .Height = 26, .FontSize = 12}
            Grid.SetColumn(button, 1)
            AddHandler button.Click, Sub(sender As Object, e As MouseButtonEventArgs)
                                          Dim list = GetIgnoredRules(source)
                                          list.RemoveAll(Function(x) String.Equals(x, key, StringComparison.OrdinalIgnoreCase))
                                          SaveIgnoredSelections(source, list)
                                          CurrentPlan = Nothing
                                          RefreshIgnoreRules()
                                          RenderPlan()
                                      End Sub
            row.Children.Add(text)
            row.Children.Add(button)
            PanIgnore.Children.Add(row)
        Next
    End Sub

    Private Sub BtnAddIgnore_Click() Handles BtnAddIgnore.Click
        If SelectedIndex < 0 OrElse SelectedIndex >= Sources.Count Then
            MyMsgBox("请先添加同步源。")
            Return
        End If
        Dim rule = MyMsgBoxInput("添加忽略规则",
                                 "支持精确路径、目录（以 / 结尾）与通配符，例如 config/ 或 mods/*.jar。",
                                 "", Nothing, "config/")
        If String.IsNullOrWhiteSpace(rule) Then Return
        Dim source = Sources(SelectedIndex)
        Dim rules = GetIgnoredRules(source)
        rules.Add(rule.Trim())
        SaveIgnoredSelections(source, rules)
        CurrentPlan = Nothing
        RefreshIgnoreRules()
        RenderPlan()
    End Sub

#End Region

#Region "记录与恢复点"

    Private Sub BtnRecordsRefresh_Click() Handles BtnRecordsRefresh.Click
        RefreshRecords()
    End Sub

    Private Sub RefreshRecords()
        PanHistory.Children.Clear()
        PanBackups.Children.Clear()
        Dim entries = LoadIotaHistory().OfType(Of JObject)().Reverse().Take(15).ToList()
        If entries.Count = 0 Then
            AddTextLine(PanHistory, "还没有同步记录。")
        Else
            For Each entry In entries
                AddTextLine(PanHistory,
                            $"{entry("time")}  {entry("result")}  {entry("fileCount")} 个文件  {entry("message")}",
                            0.75, 12)
            Next
        End If
        If SelectedIndex < 0 OrElse SelectedIndex >= Sources.Count Then
            AddTextLine(PanBackups, "请先选择同步源。")
            Return
        End If
        Dim path = ""
        Try
            path = ResolveInstancePath(Sources(SelectedIndex))
        Catch ex As Exception
            Logger.Warn(ex, "解析恢复点目录失败")
        End Try
        If path = "" Then
            AddTextLine(PanBackups, "尚未绑定实例目录。")
            Return
        End If
        Dim points = LoadBackupPoints(path)
        If points.Count = 0 Then
            AddTextLine(PanBackups, "还没有恢复点。")
            Return
        End If
        For Each point In points.Take(10)
            Dim target = point
            Dim row As New Grid With {.Margin = New Thickness(0, 2, 0, 2)}
            row.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star)})
            row.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})
            Dim text As New TextBlock With {
                .Text = $"{target.CreatedAt}   {target.EntryCount} 个条目",
                .VerticalAlignment = VerticalAlignment.Center,
                .TextTrimming = TextTrimming.CharacterEllipsis}
            Grid.SetColumn(text, 0)
            Dim button As New MyButton With {.Text = "恢复", .MinWidth = 70, .Height = 26, .FontSize = 12}
            Grid.SetColumn(button, 1)
            AddHandler button.Click, Sub(sender As Object, e As MouseButtonEventArgs) RestorePoint(target)
            row.Children.Add(text)
            row.Children.Add(button)
            PanBackups.Children.Add(row)
        Next
    End Sub

    Private Sub RestorePoint(point As IotaBackupPoint)
        If MyMsgBox($"确定要恢复到 {point.CreatedAt} 的同步前状态吗？{vbCrLf}同名文件会被覆盖。",
                    "恢复备份", "恢复", "取消", IsWarn:=True) <> 1 Then Return
        RunInThread(Sub()
                        Try
                            RestoreBackupPoint(point)
                            RunInUi(Sub()
                                        CurrentPlan = Nothing
                                        RefreshSources()
                                    End Sub)
                        Catch ex As Exception
                            RunInUi(Sub()
                                        MyMsgBox("恢复失败：" & ex.Message, "恢复失败", IsWarn:=True)
                                    End Sub)
                        End Try
                    End Sub)
    End Sub

#End Region

#Region "工具"

    Private Function SourceInfoText(source As JObject) As String
        Dim parts As New List(Of String)
        parts.Add(If(source("address")?.ToString(), ""))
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

    Private Sub AddTextLine(panel As StackPanel, text As String,
                            Optional opacity As Double = 0.9, Optional fontSize As Double = 13)
        panel.Children.Add(New TextBlock With {
            .Text = text,
            .TextWrapping = TextWrapping.Wrap,
            .FontSize = fontSize,
            .Opacity = opacity,
            .Margin = New Thickness(0, 2, 0, 2)})
    End Sub

#End Region

End Class