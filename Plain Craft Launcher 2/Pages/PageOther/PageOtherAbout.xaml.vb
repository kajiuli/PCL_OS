Public Class PageOtherAbout

    Private Shadows IsLoaded As Boolean = False
    Private Sub PageOtherAbout_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded

        '重复加载部分
        PanBack.ScrollToHome()

        '非重复加载部分
        If IsLoaded Then Return
        IsLoaded = True

        ItemAboutPcl.Info = ItemAboutPcl.Info.Replace("%VERSION%", VersionDisplay).Replace("%VERSIONCODE%", VersionCode).Replace("%BRANCH%", CInt(BuildType))

        '异步拉取爱发电赞助者名单（失败时保留界面上的固定名单）
        LoadAfdianSponsors()


    End Sub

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
                Dim names As New System.Collections.Generic.List(Of String)
                For Each item In list
                    '接口返回格式：{"user_id":..,"name":..,"avatar":..}，部分旧格式嵌套在 user 下
                    Dim nameNode = item("name")
                    If nameNode Is Nothing Then nameNode = item("user")("name")
                    If nameNode IsNot Nothing AndAlso Not String.IsNullOrWhiteSpace(nameNode.ToString()) Then names.Add(nameNode.ToString())
                Next
                If names.Count = 0 Then Return
                RunInUi(Sub()
                            LabSponsorTip.Text = $"感谢以下 {names.Count} 位赞助者对 PCL OS 的支持！"
                            PanSponsorNames.Children.Clear()
                            For Each sponsorName In names
                                Dim tag As New Border With {
                                    .Margin = New Thickness(0, 0, 7, 7),
                                    .Padding = New Thickness(9, 3, 9, 3),
                                    .CornerRadius = New CornerRadius(9)}
                                tag.SetResourceReference(Border.BackgroundProperty, "ColorBrush7")
                                tag.Child = New TextBlock With {.Text = sponsorName, .FontSize = 12}
                                PanSponsorNames.Children.Add(tag)
                            Next
                        End Sub)
            End Using
        Catch
            '网络不可用或接口异常时忽略，继续显示固定名单
        End Try
    End Sub

End Class
