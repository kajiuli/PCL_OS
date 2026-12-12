Public Class PageIotaLeft

    Private IsLoad As Boolean = False

    Private Sub PageIotaLeft_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        Dim Index As Integer = If(FrmIota Is Nothing, 0, FrmIota.CurrentSection)
        If IsLoad AndAlso CType(PanItem.Children(Index), MyListItem).Checked Then Return
        IsLoad = True
        CType(PanItem.Children(Index), MyListItem).SetChecked(True, False, False)
    End Sub

    Private Sub PageCheck(sender As MyListItem, e As RouteEventArgs) Handles ItemSource.Check, ItemOverview.Check, ItemPlan.Check, ItemOptional.Check
        If sender.Tag Is Nothing Then Return
        If FrmIota Is Nothing Then Return
        FrmIota.SelectSection(Val(sender.Tag))
    End Sub

End Class
