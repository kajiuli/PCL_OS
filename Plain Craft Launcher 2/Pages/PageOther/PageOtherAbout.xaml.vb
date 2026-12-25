Public Class PageOtherAbout

    Private Shadows IsLoaded As Boolean = False
    Private Sub PageOtherAbout_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded

        '重复加载部分
        PanBack.ScrollToHome()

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

    '隐藏入口：连续点 5 次「Plain Craft Launcher (PCL) OS」这一行，才去做开发者验证
    Private DevClickCount As Integer = 0
    Private DevClickTime As Date = Date.MinValue

    Private Sub BarDevTrigger_MouseLeftButtonUp(sender As Object, e As MouseButtonEventArgs) Handles BarDevTrigger.MouseLeftButtonUp
        If ModGithub.GithubDeveloper Then Return
        '间隔超过 1.2 秒就当作重新开始数
        If (Date.Now - DevClickTime).TotalMilliseconds > 1200 Then DevClickCount = 0
        DevClickTime = Date.Now
        DevClickCount += 1
        If DevClickCount < 5 Then Return
        DevClickCount = 0
        VerifyDeveloper()
    End Sub

    '开发者：先让用户挑验证方式，再走对应流程
    Private Sub VerifyDeveloper()
        Dim Choice As Integer = MyMsgBox(
            "选一种方式验证开发者身份。" & vbCrLf &
            "YubiKey 5C NFC：只用本机的钥匙，不联网，插上后按提示输入 PIN 就行。" & vbCrLf &
            "GitHub 账号：走网页授权，需要浏览器和网络。",
            "开发者验证", "YubiKey 5C NFC", "GitHub 账号")
        If Choice = 1 Then
            VerifyDeveloperByKey()
        ElseIf Choice = 2 Then
            VerifyDeveloperByGithub()
        End If
    End Sub

    '开发者：本机 YubiKey 挑战签名，不联网
    Private Sub VerifyDeveloperByKey()
        Dim ErrorText As String = ""
        Dim Cert As System.Security.Cryptography.X509Certificates.X509Certificate2
        Cert = ModSign.PickDeveloperCert(ErrorText)
        If Cert Is Nothing Then
            If ErrorText <> "" Then Hint(ErrorText, HintType.Red)
            Return
        End If
        Hint("请插入 YubiKey 5C NFC，并在系统弹框里输入 PIN……", HintType.Blue)
        RunInThread(
            Sub()
                Dim Result As String = ModSign.VerifyDeveloperKey(Cert)
                RunInUi(Sub()
                            If Result = "" Then
                                ModGithub.SetYubikeyDeveloper(True)
                                Hint("YubiKey 验证通过，开发者功能已解锁", HintType.Green)
                            Else
                                Hint(Result, HintType.Red)
                            End If
                            FrmMain.RefreshDeveloperMenu()
                            FrmMain.PageChange(FormMain.PageType.Other, FormMain.PageSubType.OtherAbout)
                        End Sub)
            End Sub)
    End Sub

    '开发者：GitHub Device Flow 验证身份
    Private Sub VerifyDeveloperByGithub()
        Hint("正在打开 GitHub 验证……", HintType.Blue)
        RunInThread(
            Sub()
                GithubStartDeviceAuth()
                RunInUi(Sub()
                            FrmMain.RefreshDeveloperMenu()
                            FrmMain.PageChange(FormMain.PageType.Other, FormMain.PageSubType.OtherAbout)
                        End Sub)
            End Sub)
    End Sub

    '赞助者条目：昵称与头像地址
    Private Class SponsorItem
        Public Name As String = ""
        Public Avatar As String = ""
    End Class

    '爱发电创作者 ID（PCL OS 的赞助页）
    Private Const AfdianUserId As String = "e413149630dc11ef811a5254001e7c00"
    '缓存有效期：这段时间内直接用本地缓存，连请求都不发
    Private Const AfdianCacheHours As Integer = 24

    '缓存文件位置：%TEMP%\PCL\AfdianSponsors.json
    Private ReadOnly Property AfdianCachePath As String
        Get
            Return PathTemp & "AfdianSponsors.json"
        End Get
    End Property

    Private Async Sub LoadAfdianSponsors()
        '有效期内的缓存直接拿来渲染，不联网
        Dim cached As List(Of SponsorItem) = ReadAfdianCache(AfdianCacheHours)
        If cached IsNot Nothing Then
            RenderSponsors(cached)
            Return
        End If
        Try
            Using client As New System.Net.Http.HttpClient()
                client.Timeout = TimeSpan.FromSeconds(12)
                Dim url As String = "https://afdian.com/api/creator/get-sponsors?user_id=" & AfdianUserId & "&page=1&per_page=50"
                Dim raw As String = Await client.GetStringAsync(url)
                Dim root = Newtonsoft.Json.Linq.JObject.Parse(raw)
                If root("ec") Is Nothing OrElse root("ec").ToString() <> "200" Then Return
                Dim list = TryCast(root("data")("list"), Newtonsoft.Json.Linq.JArray)
                If list Is Nothing OrElse list.Count = 0 Then Return
                Dim sponsors As New List(Of SponsorItem)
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
                '拉成功就写缓存，下次启动直接读
                SaveAfdianCache(sponsors)
                RenderSponsors(sponsors)
            End Using
        Catch
            '网络不可用：退回上一次的旧缓存（不看有效期）；连旧缓存都没有，才保留界面上的固定名单
            Dim stale As List(Of SponsorItem) = ReadAfdianCache()
            If stale IsNot Nothing Then RenderSponsors(stale)
        End Try
    End Sub

    '把一份名单写进缓存，同时记下写入时间
    Private Sub SaveAfdianCache(sponsors As List(Of SponsorItem))
        Try
            Dim root As New Newtonsoft.Json.Linq.JObject
            root.Add("time", New Newtonsoft.Json.Linq.JValue(Date.Now.ToString("yyyy-MM-dd HH:mm:ss")))
            Dim arr As New Newtonsoft.Json.Linq.JArray
            For Each sponsor In sponsors
                Dim item As New Newtonsoft.Json.Linq.JObject
                item.Add("name", New Newtonsoft.Json.Linq.JValue(sponsor.Name))
                item.Add("avatar", New Newtonsoft.Json.Linq.JValue(sponsor.Avatar))
                arr.Add(item)
            Next
            root.Add("list", arr)
            IO.File.WriteAllText(AfdianCachePath, root.ToString(Newtonsoft.Json.Formatting.None), System.Text.Encoding.UTF8)
        Catch
            '缓存写不进去不影响显示
        End Try
    End Sub

    '读缓存。MaxHours < 0 表示不检查缓存年龄（断网时用来兜底）；没有可用缓存返回 Nothing
    Private Function ReadAfdianCache(Optional MaxHours As Integer = -1) As List(Of SponsorItem)
        Try
            Dim path As String = AfdianCachePath
            If Not IO.File.Exists(path) Then Return Nothing
            Dim root = Newtonsoft.Json.Linq.JObject.Parse(IO.File.ReadAllText(path, System.Text.Encoding.UTF8))
            If MaxHours >= 0 Then
                Dim stamp As Date
                If Not Date.TryParse(If(root("time") Is Nothing, "", root("time").ToString()), stamp) Then Return Nothing
                If (Date.Now - stamp).TotalHours > MaxHours Then Return Nothing
            End If
            Dim arr = TryCast(root("list"), Newtonsoft.Json.Linq.JArray)
            If arr Is Nothing OrElse arr.Count = 0 Then Return Nothing
            Dim result As New List(Of SponsorItem)
            For Each item In arr
                Dim nameNode = item("name")
                If nameNode Is Nothing OrElse String.IsNullOrWhiteSpace(nameNode.ToString()) Then Continue For
                Dim avatarNode = item("avatar")
                result.Add(New SponsorItem With {.Name = nameNode.ToString(), .Avatar = If(avatarNode Is Nothing, "", avatarNode.ToString())})
            Next
            If result.Count = 0 Then Return Nothing
            Return result
        Catch
            '缓存文件损坏就当没有缓存
            Return Nothing
        End Try
    End Function

    '把名单画到界面上
    Private Sub RenderSponsors(sponsors As List(Of SponsorItem))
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
    End Sub

End Class
