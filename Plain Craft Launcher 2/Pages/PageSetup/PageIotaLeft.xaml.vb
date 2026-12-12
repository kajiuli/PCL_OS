Public Class PageIotaLeft

    Private IsLoad As Boolean = False

    Private Sub PageIotaLeft_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        If IsLoad Then Return
        IsLoad = True
        If Not ItemSource.Checked Then ItemSource.SetChecked(True, False, False)
    End Sub

    Private Sub PageCheck(sender As MyListItem, e As RouteEventArgs) Handles ItemSource.Check, ItemOverview.Check, ItemPlan.Check, ItemOptional.Check
        If sender.Tag Is Nothing Then Return
        If FrmIota Is Nothing Then Return
        FrmIota.ScrollToSection(Val(sender.Tag))
    End Sub

End Class
