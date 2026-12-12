''' <summary>
''' 同步 · 可选内容与忽略规则。
''' </summary>
Public Class PageIotaOptional

    Private Sub PageIotaOptional_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        PanBack.ScrollToHome()
        ModIotaUI.IotaRefreshOptional()
        ModIotaUI.IotaRefreshIgnoreRules()
    End Sub

    Private Sub BtnOptionalAll_Click() Handles BtnOptionalAll.Click
        ModIotaUI.IotaSetAllOptional(True)
    End Sub

    Private Sub BtnOptionalNone_Click() Handles BtnOptionalNone.Click
        ModIotaUI.IotaSetAllOptional(False)
    End Sub

    Private Sub BtnAddIgnore_Click() Handles BtnAddIgnore.Click
        ModIotaUI.IotaAddIgnoreRule()
    End Sub

End Class