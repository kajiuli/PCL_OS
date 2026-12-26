Imports System.Collections.Generic
Imports System.Linq
Imports Newtonsoft.Json.Linq

''' <summary>
''' 同步 · 同步源：管理同步码与绑定实例目录。
''' </summary>
Public Class PageIota

    Private Sub PageIota_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        PanBack.ScrollToHome()
        ModIotaUI.IotaRefreshAll()
    End Sub

    ''' <summary>
    ''' 渲染同步源列表。
    ''' </summary>
    Public Sub RenderSources()
        ModIotaUI.IotaRefreshing = True
        Try
            PanSources.Children.Clear()
            For i = 0 To ModIotaUI.IotaSources.Count - 1
                Dim index = i
                Dim item As New MyListItem With {
                    .Title = If(ModIotaUI.IotaSources(i)("instanceName")?.ToString(), "未命名实例"),
                    .Info = ModIotaUI.IotaSourceInfoText(ModIotaUI.IotaSources(i)),
                    .Type = MyListItem.CheckType.RadioBox,
                    .Height = 44,
                    .FontSize = 13,
                    .Tag = index}
                If index = ModIotaUI.IotaSelectedIndex Then item.SetChecked(True, False, False)
                AddHandler item.Check, Sub(sender As Object, e As RouteEventArgs)
                                           If ModIotaUI.IotaRefreshing Then Return
                                           ModIotaUI.IotaSelectedIndex = index
                                           ModIotaUI.IotaPlan = Nothing
                                           ModIotaUI.IotaManifest = Nothing
                                           ModIotaUI.IotaRefreshOverview()
                                           ModIotaUI.IotaRenderPlan()
                                           ModIotaUI.IotaRefreshIgnoreRules()
                                           ModIotaUI.IotaLoadManifestAsync()
                                       End Sub
                PanSources.Children.Add(item)
            Next
            If ModIotaUI.IotaSources.Count = 0 Then ModIotaUI.AddIotaTextLine(PanSources, "尚未添加同步源。")
        Finally
            ModIotaUI.IotaRefreshing = False
        End Try
    End Sub

    Private Sub BtnAdd_Click() Handles BtnAdd.Click
        AddSourceInteractive()
        ModIotaUI.IotaSources = LoadSources().OfType(Of JObject)().ToList()
        ModIotaUI.IotaSelectedIndex = ModIotaUI.IotaSources.Count - 1
        ModIotaUI.IotaPlan = Nothing
        ModIotaUI.IotaManifest = Nothing
        ModIotaUI.IotaRefreshAll()
    End Sub

    Private Sub BtnBind_Click() Handles BtnBind.Click
        If ModIotaUI.IotaSelectedIndex < 0 OrElse ModIotaUI.IotaSelectedIndex >= ModIotaUI.IotaSources.Count Then
            MyMsgBox("请先添加同步源。")
            Return
        End If
        BindSourcePath(ModIotaUI.IotaSources(ModIotaUI.IotaSelectedIndex))
        ModIotaUI.IotaPlan = Nothing
        ModIotaUI.IotaRefreshAll()
    End Sub

    Private Sub BtnRemove_Click() Handles BtnRemove.Click
        If ModIotaUI.IotaSelectedIndex < 0 OrElse ModIotaUI.IotaSelectedIndex >= ModIotaUI.IotaSources.Count Then Return
        Dim target = ModIotaUI.IotaSources(ModIotaUI.IotaSelectedIndex)
        '内置源归服主，锁死不能移；玩家只能移除自己加的那些
        If target("builtin") IsNot Nothing AndAlso CBool(target("builtin")) Then
            MyMsgBox("这是启动器内置的同步源，不能被移除。", "移除同步源")
            Return
        End If
        Dim name = If(target("instanceName")?.ToString(), "该同步源")
        If MyMsgBox($"确定要移除同步源 {name} 吗？{vbCrLf}已经同步的游戏文件不会被删除。",
                    "移除同步源", "移除", "取消") <> 1 Then Return
        RemoveSource(ModIotaUI.IotaSelectedIndex)
        ModIotaUI.IotaSelectedIndex = -1
        ModIotaUI.IotaPlan = Nothing
        ModIotaUI.IotaManifest = Nothing
        ModIotaUI.IotaRefreshAll()
    End Sub

End Class