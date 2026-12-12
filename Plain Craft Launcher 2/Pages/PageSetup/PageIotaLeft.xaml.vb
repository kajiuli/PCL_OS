Public Class PageIotaLeft

    Private IsLoad As Boolean = False
    Private IsPageSwitched As Boolean = False

    Private Sub PageIotaLeft_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        If IsLoad Then Return
        IsLoad = True
        If IsPageSwitched Then Return
        CType(PanItem.Children(PageID), MyListItem).SetChecked(True, False, False)
    End Sub

    Private Sub PageIotaLeft_Unloaded(sender As Object, e As RoutedEventArgs) Handles Me.Unloaded
        IsPageSwitched = False
    End Sub

#Region "页面切换"

    ''' <summary>
    ''' 当前页面的编号。从左往右从 0 开始计算。
    ''' </summary>
    Public PageID As FormMain.PageSubType

    Public Sub New()
        InitializeComponent()
        PageID = FormMain.PageSubType.IotaSource
    End Sub

    ''' <summary>
    ''' 勾选事件改变页面。
    ''' </summary>
    Private Sub PageCheck(sender As MyListItem, e As EventArgs) Handles ItemSource.Check, ItemOverview.Check, ItemPlan.Check, ItemOptional.Check
        If sender.Tag IsNot Nothing Then PageChange(Val(sender.Tag))
    End Sub

    ''' <summary>
    ''' 获取当前导航指定的右页面。
    ''' </summary>
    Public Function PageGet(Optional ID As FormMain.PageSubType = -1)
        If ID = -1 Then ID = PageID
        Select Case ID
            Case FormMain.PageSubType.IotaSource
                If FrmIota Is Nothing Then FrmIota = New PageIota
                Return FrmIota
            Case FormMain.PageSubType.IotaOverview
                If FrmIotaOverview Is Nothing Then FrmIotaOverview = New PageIotaOverview
                Return FrmIotaOverview
            Case FormMain.PageSubType.IotaPlan
                If FrmIotaPlan Is Nothing Then FrmIotaPlan = New PageIotaPlan
                Return FrmIotaPlan
            Case FormMain.PageSubType.IotaOptional
                If FrmIotaOptional Is Nothing Then FrmIotaOptional = New PageIotaOptional
                Return FrmIotaOptional
            Case Else
                Throw New Exception("未知的同步子页面种类：" & ID)
        End Select
    End Function

    ''' <summary>
    ''' 切换现有页面。
    ''' </summary>
    Public Sub PageChange(ID As FormMain.PageSubType)
        If PageID = ID Then Return
        AniControlEnabled += 1
        IsPageSwitched = True
        Try
            PageChangeRun(PageGet(ID))
            PageID = ID
        Catch ex As Exception
            Logger.Error(ex, $"切换分页面失败（ID {ID}）")
        Finally
            AniControlEnabled -= 1
        End Try
    End Sub

    Private Shared Sub PageChangeRun(Target As MyPageRight)
        AniStop("FrmMain PageChangeRight")
        If Target.Parent IsNot Nothing Then Target.SetValue(ContentPresenter.ContentProperty, Nothing)
        FrmMain.PageRight = Target
        CType(FrmMain.PanMainRight.Child, MyPageRight).PageOnExit()
        AniStart({
            AaCode(
            Sub()
                CType(FrmMain.PanMainRight.Child, MyPageRight).PageOnForceExit()
                FrmMain.PanMainRight.Child = FrmMain.PageRight
                FrmMain.PageRight.Opacity = 0
            End Sub, 130),
            AaCode(
            Sub()
                FrmMain.PageRight.Opacity = 1
                FrmMain.PageRight.PageOnEnter()
            End Sub, 30, True)
        }, "PageLeft PageChange")
    End Sub

#End Region

End Class