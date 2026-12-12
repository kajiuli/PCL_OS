Public Class PageIotaLeft

    Private Sub ItemAdd_Click(sender As Object, e As MouseButtonEventArgs) Handles ItemAdd.Click
        If FrmIota Is Nothing Then Return
        FrmIota.AddSourceAction()
    End Sub

    Private Sub ItemBind_Click(sender As Object, e As MouseButtonEventArgs) Handles ItemBind.Click
        If FrmIota Is Nothing Then Return
        FrmIota.BindSourceAction()
    End Sub

    Private Sub ItemRemove_Click(sender As Object, e As MouseButtonEventArgs) Handles ItemRemove.Click
        If FrmIota Is Nothing Then Return
        FrmIota.RemoveSourceAction()
    End Sub

    Private Sub ItemRefresh_Click(sender As Object, e As MouseButtonEventArgs) Handles ItemRefresh.Click
        If FrmIota Is Nothing Then Return
        FrmIota.RefreshStateAction()
    End Sub

    Private Sub ItemTest_Click(sender As Object, e As MouseButtonEventArgs) Handles ItemTest.Click
        If FrmIota Is Nothing Then Return
        FrmIota.TestConnectionAction()
    End Sub

    Private Sub ItemDiagnostic_Click(sender As Object, e As MouseButtonEventArgs) Handles ItemDiagnostic.Click
        If FrmIota Is Nothing Then Return
        FrmIota.ExportDiagnosticAction()
    End Sub

End Class
