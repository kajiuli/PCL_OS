''' <summary>
''' 同步 · 同步概览：当前同步源、实例目录、服务端版本与最近状态。
''' </summary>
Public Class PageIotaOverview

    Private Sub PageIotaOverview_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        PanBack.ScrollToHome()
        ModIotaUI.IotaRefreshOverview()
    End Sub

    Private Sub BtnRefresh_Click() Handles BtnRefresh.Click
        ClearManifestCache()
        ModIotaUI.IotaRefreshAll()
    End Sub

    Private Sub BtnTest_Click() Handles BtnTest.Click
        ModIotaUI.IotaTestConnection()
    End Sub

    Private Sub BtnDiagnostic_Click() Handles BtnDiagnostic.Click
        ModIotaUI.IotaExportDiagnostic()
    End Sub

End Class