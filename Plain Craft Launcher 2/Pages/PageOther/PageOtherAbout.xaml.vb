Public Class PageOtherAbout

    Private Shadows IsLoaded As Boolean = False
    Private Sub PageOtherAbout_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded

        '重复加载部分
        PanBack.ScrollToHome()
        '开发者工具：卡片常驻，未验证只给验证按钮，验证后给工具按钮
        Dim IsDev As Boolean = ModGithub.GithubDeveloper
        CardDeveloper.Visibility = Visibility.Visible
        BtnDeveloperVerify.Visibility = If(IsDev, Visibility.Collapsed, Visibility.Visible)
        BtnDeveloperDevPlan.Visibility = If(IsDev, Visibility.Visible, Visibility.Collapsed)
        BtnDeveloperSign.Visibility = If(IsDev, Visibility.Visible, Visibility.Collapsed)
        BtnDeveloperExportSkin.Visibility = If(IsDev, Visibility.Visible, Visibility.Collapsed)

        '非重复加载部分
        If IsLoaded Then Return
        IsLoaded = True

        '正式发布只显示版本号；测试包和调试包才把内部版本码一并显示出来，方便排查
        Dim VersionText As String = VersionDisplay
        If BuildTag <> "" Then VersionText &= $"（{VersionCode}.{CInt(BuildType)}）"
        ItemAboutPcl.Info = ItemAboutPcl.Info.Replace("%VERSION%", VersionText)

        '异步拉取爱发电赞助者名单（失败时保留界面上的固定名单）
        LoadAfdianSponsors()


    End Sub

    '开发者：模拟赞助档位
    Private Sub BtnDeveloperDevPlan_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnDeveloperDevPlan.Click
        ModAfdian.DevPlanInteractive()
    End Sub

    '开发者：用本机证书给 exe 签名
    Private Sub BtnDeveloperSign_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnDeveloperSign.Click
        ModSign.SignInteractive()
    End Sub

    '开发者：走 GitHub Device Flow 验证身份
    Private Sub BtnDeveloperVerify_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnDeveloperVerify.Click
        RunInThread(
            Sub()
                GithubStartDeviceAuth()
                RunInUi(Sub() FrmMain.PageChange(FormMain.PageType.Other, FormMain.PageSubType.OtherAbout))
            End Sub)
    End Sub

    '开发者：导出当前 3D 控件读到的皮肤原图
    Private Sub BtnDeveloperExportSkin_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnDeveloperExportSkin.Click
        If FrmLaunchRight Is Nothing Then
            Hint("启动页还没加载", HintType.Red)
            Return
        End If
        FrmLaunchRight.Skin3D.ExportSkin()
    End Sub

    '赞助者条目：昵称与头像地址
    Private Class SponsorItem
        Public Name As String = ""
        Public Avatar As String = ""
    End Class

    '爱发电创作者 ID（PCL OS 的赞助页）
    Private Const AfdianUserId As String = "e413149630dc11ef811a5254001e7c00"

    Private Async Sub LoadAfdianSponsors()
        Try
            Using client As New System.Net.Http.HttpClient()
                client.Timeout = TimeSpan.FromSeconds(12)
                Dim url As String = "https://afdian.com/api/creator/get-sponsors?user_id=" & AfdianUserId & "&page=1&per_page=50"
                Dim raw As String = Await client.GetStringAsync(url)
                Dim root = Newtonsoft.Json.Linq.JObject.Parse(raw)
                If root("ec") Is Nothing OrElse root("ec").ToString() <> "200" Then Return
                Dim list = TryCast(root("data")("list"), Newtonsoft.Json.Linq.JArray)
                If list Is Nothing OrElse list.Count = 0 Then Return
                Dim sponsors As New System.Collections.Generic.List(Of SponsorItem)
                For Each item In list
                    '接口返回格式：{"user_id":..,"name":..,"avatar":..}，部分旧格式嵌套在 user 下
                    Dim nameNode = item("name")
                    If nameNode Is Nothing Then nameNode = item("user")("name")
                    If nameNode Is Nothing OrElse String.IsNullOrWhiteSpace(nameNode.ToString()) Then Continue For
                    Dim avatarNode = item("avatar")
                    If avatarNode Is Nothing Then avatarNode = item("user")("avatar")
                    sponsors.Add(New SponsorItem With {.Name = nameNode.ToString(), .Avatar = If(avatarNode Is Nothing, "", avatarNode.ToString())})
                Next
                If sponsors.Count = 0 Then Return
                RunInUi(Sub()
                            LabSponsorTip.Text = $"感谢以下 {sponsors.Count} 位赞助者对 PCL OS 的支持！"
                            PanSponsorNames.Children.Clear()
                            For Each sponsor In sponsors
                                Dim tag As New Border With {
                                    .Margin = New Thickness(0, 0, 7, 7),
                                    .Padding = New Thickness(6, 2, 10, 2),
                                    .CornerRadius = New CornerRadius(9)}
                                tag.SetResourceReference(Border.BackgroundProperty, "ColorBrush7")
                                Dim row As New StackPanel With {.Orientation = Orientation.Horizontal}
                                '头像：圆形裁切，加载失败时留空不影响昵称
                                Dim avatarBorder As New Border With {
                                    .Width = 18, .Height = 18,
                                    .CornerRadius = New CornerRadius(9),
                                    .Margin = New Thickness(0, 0, 6, 0),
                                    .VerticalAlignment = VerticalAlignment.Center,
                                    .ClipToBounds = True}
                                If sponsor.Avatar = "" Then
                                    '没有头像时用一个淡色圆点占位，保持对齐
                                    avatarBorder.Background = New SolidColorBrush(Color.FromArgb(28, 0, 0, 0))
                                Else
                                    Try
                                        '按显示尺寸解码，省内存；异步下载，不卡界面
                                        Dim source As New BitmapImage With {
                                            .DecodePixelWidth = 18,
                                            .CreateOptions = BitmapCreateOptions.DelayCreation}
                                        source.BeginInit()
                                        source.UriSource = New Uri(sponsor.Avatar, UriKind.Absolute)
                                        source.EndInit()
                                        Dim avatarImage As New Image With {
                                            .Width = 18, .Height = 18,
                                            .Stretch = Stretch.UniformToFill,
                                            .Source = source}
                                        '下载失败就换成淡色占位，不至于留个空白
                                        AddHandler source.DownloadFailed,
                                            Sub()
                                                avatarBorder.Child = Nothing
                                                avatarBorder.Background = New SolidColorBrush(Color.FromArgb(28, 0, 0, 0))
                                            End Sub
                                        avatarBorder.Child = avatarImage
                                    Catch
                                        '头像地址不合法时只显示名字
                                        avatarBorder.Background = New SolidColorBrush(Color.FromArgb(28, 0, 0, 0))
                                    End Try
                                End If
                                row.Children.Add(avatarBorder)
                                row.Children.Add(New TextBlock With {.Text = sponsor.Name, .FontSize = 12,
                                                                     .VerticalAlignment = VerticalAlignment.Center})
                                tag.Child = row
                                PanSponsorNames.Children.Add(tag)
                            Next
                        End Sub)
            End Using
        Catch
            '网络不可用或接口异常时忽略，继续显示固定名单
        End Try
    End Sub

End Class
