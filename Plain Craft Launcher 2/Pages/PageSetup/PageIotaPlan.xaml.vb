''' <summary>
''' 同步 · 同步与差异：扫描差异、处理冲突、执行同步。
''' </summary>
Public Class PageIotaPlan

    Private IsProgressBound As Boolean = False

    Private Sub PageIotaPlan_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        PanBack.ScrollToHome()
        If Not IsProgressBound Then
            IsProgressBound = True
            AddHandler IotaSyncProgressChanged, AddressOf OnSyncProgressChanged
        End If
        ModIotaUI.IotaRenderPlan()
    End Sub

    Private Sub PageIotaPlan_Unloaded(sender As Object, e As RoutedEventArgs) Handles Me.Unloaded
        If IsProgressBound Then
            RemoveHandler IotaSyncProgressChanged, AddressOf OnSyncProgressChanged
            IsProgressBound = False
        End If
    End Sub

    Private Sub BtnScan_Click() Handles BtnScan.Click
        ModIotaUI.IotaScan()
    End Sub

    Private Sub BtnSync_Click() Handles BtnSync.Click
        ModIotaUI.IotaSyncNow()
    End Sub

    Private Sub BtnCancel_Click() Handles BtnCancel.Click
        CancelIotaSync()
        LabProgress.Text = "正在取消……"
    End Sub

    Private Sub BtnConflictServer_Click() Handles BtnConflictServer.Click
        ModIotaUI.IotaSetConflictMode(True)
    End Sub

    Private Sub BtnConflictLocal_Click() Handles BtnConflictLocal.Click
        ModIotaUI.IotaSetConflictMode(False)
    End Sub

    Private Sub OnSyncProgressChanged(sender As Object, e As IotaSyncProgressEventArgs)
        RunInUi(Sub() ModIotaUI.IotaShowProgress(e))
    End Sub

End Class