Public Class PageDeveloper

    Private Sub PageDeveloper_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        PanBack.ScrollToHome()
        '兜底：不是开发者却进来了，直接弹回关于页
        If Not ModGithub.GithubDeveloper Then
            Hint("开发者身份已失效，请回到「关于」重新验证", HintType.Red)
            FrmMain.PageChange(FormMain.PageType.About)
            Return
        End If
        '身份来源按实际验证方式显示：钥匙验证的显示 YubiKey，GitHub 验证的显示 GitHub
        ItemDeveloperIdentity.Title = If(ModGithub.YubikeyDeveloper,
                                         "当前身份：YubiKey 5C NFC",
                                         "当前身份：GitHub 开发者验证")
        FrmMain.RefreshDeveloperMenu()
    End Sub

    '开发者：挑一个赞助档位来模拟，只解锁该档位对应的主题
    Private Sub BtnDeveloperDevPlan_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnDeveloperDevPlan.Click
        ModAfdian.DevPlanInteractive()
    End Sub

    '开发者：给 exe 签名
    Private Sub BtnDeveloperSign_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnDeveloperSign.Click
        ModSign.SignInteractive()
    End Sub

    '开发者：导出当前 3D 控件读到的皮肤原图
    Private Sub BtnDeveloperExportSkin_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnDeveloperExportSkin.Click
        If FrmLaunchRight Is Nothing Then
            Hint("启动页还没加载", HintType.Red)
            Return
        End If
        FrmLaunchRight.Skin3D.ExportSkin()
    End Sub

End Class
