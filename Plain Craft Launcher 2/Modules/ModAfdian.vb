Imports System.Collections.Generic
Imports System.Text
Imports Newtonsoft.Json.Linq

''' <summary>
''' 爱发电解锁：直接读爱发电的公开赞助者名单，不需要登录、不需要 API token、不需要自建服务器。
''' 名单里只有 user_id 和昵称，没有档位和有效期，所以只判断"赞助过没有"。
''' 想让档位精确、按月失效，得换成官方 query-sponsor 接口（要创作者 token，必须放服务器上）。
''' </summary>
Friend Module ModAfdian

#Region "配置"

    ''' <summary>爱发电公开赞助者名单接口（无需鉴权）。</summary>
    Private Const AfdianSponsorListUrl As String = "https://afdian.com/api/creator/get-sponsors"
    ''' <summary>创作者的 user_id，用来查这份名单。</summary>
    Private Const AfdianCreatorId As String = "e413149630dc11ef811a5254001e7c00"
    ''' <summary>自建校验接口的域名，按顺序试：主域名挂了自动用备用。</summary>
    Private ReadOnly AfdianCheckHosts As String() = {
        "https://pcl.57016298.xyz",
        "https://pcl.kajiuli.cn"
    }
    ''' <summary>上一次跑通的域名，下次优先用它，省一次超时。</summary>
    Private AfdianCheckHostCached As String
    ''' <summary>赞助主页。</summary>
    Friend Const AfdianSponsorUrl As String = "https://afdian.com/a/kajiuli"
    ''' <summary>解锁档位的下单链接。</summary>
    Friend Const AfdianRequiredItemUrl As String = "https://afdian.com/item/981173ea2aad11f18e4052540025c377"

#End Region

#Region "解锁状态"

    '身份存成 uid:xxx
    Private Const IdentityKey As String = "SecretAfdianUserId"
    Private Const UnlockKey As String = "SecretAfdianUnlocked"

    ''' <summary>主题颜色是否可用：爱发电解锁，或者通过 GitHub 验证为仓库开发者。</summary>
    Friend ReadOnly Property ThemeUnlocked As Boolean
        Get
            Return DonationUnlocked OrElse GithubDeveloper
        End Get
    End Property

    ''' <summary>是否已经通过爱发电解锁。</summary>
    Friend ReadOnly Property DonationUnlocked As Boolean
        Get
            Return Settings.Get(Of Boolean)(UnlockKey)
        End Get
    End Property

    ''' <summary>本地记住的身份。</summary>
    Friend ReadOnly Property AfdianIdentity As String
        Get
            Return Settings.Get(Of String)(IdentityKey)
        End Get
    End Property

#End Region

#Region "解锁流程"

    ''' <summary>点「我已赞赏解锁」：填爱发电 ID 或昵称，查公开赞助者名单。</summary>
    Friend Sub AfdianUnlockInteractive()
        Dim Answer As String = MyMsgBoxInput("我已赞赏解锁",
            "最省事：把爱发电主页链接整个粘进来（形如 afdian.com/u/xxxx），我自动提取。" & vbCrLf &
            "也可以直接填用户 ID 或昵称。" & vbCrLf & vbCrLf &
            "还没赞助？留空点确定，我给你打开赞助页面。",
            "", Nothing, "主页链接 / ID / 昵称（可留空）")
        If Answer Is Nothing Then Return
        Dim Key As String = NormalizeIdentity(Answer)
        If Key = "" Then
            OpenWebsite(AfdianSponsorUrl)
            Return
        End If
        AfdianVerifyIdentity("uid:" & Key)
    End Sub

    ''' <summary>把主页链接、带空格的输入整理成 user_id 或昵称。</summary>
    Private Function NormalizeIdentity(Text As String) As String
        If Text Is Nothing Then Return ""
        Dim Value As String = Text.Trim().TrimEnd("/"c)
        '形如 https://afdian.com/u/<id> 的链接，直接抠出 id
        Const Marker As String = "/u/"
        Dim Index As Integer = Value.IndexOf(Marker, StringComparison.OrdinalIgnoreCase)
        If Index >= 0 Then
            Dim Rest As String = Value.Substring(Index + Marker.Length)
            Dim Cut As Integer = Rest.IndexOfAny(New Char() {"?"c, "#"c, "/"c})
            If Cut >= 0 Then Rest = Rest.Substring(0, Cut)
            If Rest <> "" Then Return Rest
        End If
        Return Value
    End Function

    Private Sub AfdianVerifyIdentity(Identity As String)
        RunInThread(Sub()
                        Dim Result As Integer = AfdianCheckSponsor(Identity)
                        RunInUi(Sub()
                                    Select Case Result
                                        Case 1
                                            Settings.Set(IdentityKey, Identity)
                                            Settings.Set(UnlockKey, True)
                                            Hint("感谢支持！主题颜色已解锁", HintType.Green)
                                        Case 0
                                            Settings.Set(UnlockKey, False)
                                            Hint("没在赞助名单里找到这个账号", HintType.Red)
                                            If MyMsgBox("没找到你。" & vbCrLf & vbCrLf &
                                                        "可能是填的名字和爱发电不一致（昵称改过就对不上了），改成填用户 ID 再试一次通常就好了。" & vbCrLf &
                                                        "要去赞助页面看看吗？",
                                                        "还没解锁", "去看看", "算了") = 1 Then OpenWebsite(AfdianSponsorUrl)
                                        Case Else
                                            Hint("连不上爱发电，检查一下网络再试", HintType.Red)
                                    End Select
                                End Sub)
                    End Sub)
    End Sub

    ''' <summary>
    ''' 在公开赞助者名单里找这个账号。
    ''' 返回 1 = 找到，0 = 没有，-1 = 连不上。
    ''' </summary>
    Private Function AfdianCheckSponsor(Identity As String) As Integer
        Dim Key As String = If(Identity.StartsWith("uid:"), Identity.Substring(4), Identity)
        If Key = "" Then Return 0
        '先问自己的接口，那里能认档位和有效期
        Dim ServerResult As Integer = AfdianCheckByServer(Key)
        If ServerResult >= 0 Then Return ServerResult
        '接口挂了就退回公开名单，只判断赞助过没有
        Return AfdianCheckByPublicList(Key)
    End Function

    ''' <summary>问自建接口：1 = 已解锁，0 = 没有，-1 = 连不上。主域名不通就换备用域名。</summary>
    Private Function AfdianCheckByServer(Key As String) As Integer
        For Each Host As String In AfdianHostsInOrder()
            Try
                Dim Result As String = NetRequestByClientRetry(Host & "/api/afdian-check", HttpMethod.Post,
                                                               Content:="uid=" & Uri.EscapeDataString(Key),
                                                               ContentType:="application/x-www-form-urlencoded",
                                                               RequireJson:=True)
                Dim json As JObject = JObject.Parse(Result)
                Dim ok = json("ok")
                If ok IsNot Nothing AndAlso ok.Type = JTokenType.Boolean Then
                    AfdianCheckHostCached = Host
                    Return If(ok.Value(Of Boolean)(), 1, 0)
                End If
                Logger.Warn($"校验接口返回看不懂的内容：{Result}")
            Catch ex As Exception
                Logger.Warn(ex, $"校验接口 {Host} 不可用")
            End Try
        Next
        AfdianCheckHostCached = Nothing
        Return -1
    End Function

    ''' <summary>域名顺序：上次通了的那台排最前，其余按默认顺序补在后面。</summary>
    Private Function AfdianHostsInOrder() As String()
        Dim Ordered As New List(Of String)
        If AfdianCheckHostCached <> "" Then Ordered.Add(AfdianCheckHostCached)
        For Each Host As String In AfdianCheckHosts
            If Host <> AfdianCheckHostCached Then Ordered.Add(Host)
        Next
        Return Ordered.ToArray()
    End Function

    ''' <summary>翻公开赞助者名单。</summary>
    Private Function AfdianCheckByPublicList(Key As String) As Integer
        Try
            For Page As Integer = 1 To 20 '一页 10 个，最多翻 200 人
                Dim Url As String = $"{AfdianSponsorListUrl}?user_id={AfdianCreatorId}&page={Page}&per_page=10"
                Dim Result As String = NetRequestByClientRetry(Url, RequireJson:=True)
                Dim json As JObject = JObject.Parse(Result)
                If If(json("ec")?.ToString(), "") <> "200" Then Return -1
                Dim SponsorList As JToken = json("data")?("list")
                If SponsorList Is Nothing OrElse SponsorList.Type <> JTokenType.Array Then Exit For
                For Each Item As JToken In SponsorList
                    Dim ItemId As String = If(Item("user_id")?.ToString(), "")
                    Dim ItemName As String = If(Item("name")?.ToString(), "")
                    If ItemId.Equals(Key, StringComparison.OrdinalIgnoreCase) OrElse
                       ItemName.Equals(Key, StringComparison.OrdinalIgnoreCase) Then Return 1
                Next
                If SponsorList.Count = 0 Then Exit For
                If If(json("data")?("has_more")?.ToString(), "0") <> "1" Then Exit For
            Next
            Return 0
        Catch ex As Exception
            Logger.Warn(ex, "查询爱发电赞助名单失败")
            Return -1
        End Try
    End Function

    ''' <summary>启动时静默复验一次；连不上就保持原状，避免断网把人踢回未解锁。</summary>
    Friend Sub AfdianRefreshUnlock()
        If AfdianIdentity = "" Then Return
        RunInThread(Sub()
                        Select Case AfdianCheckSponsor(AfdianIdentity)
                            Case 0
                                If DonationUnlocked Then
                                    Settings.Set(UnlockKey, False)
                                    Logger.Info("爱发电赞助名单里已没有该账号，解锁取消")
                                End If
                            Case 1
                                If Not DonationUnlocked Then Settings.Set(UnlockKey, True)
                        End Select
                    End Sub)
    End Sub

    ''' <summary>清除本地身份与解锁标记。</summary>
    Friend Sub AfdianSignOut()
        Settings.Set(IdentityKey, "")
        Settings.Set(UnlockKey, False)
        Hint("已解除爱发电绑定", HintType.Blue)
    End Sub

#End Region

End Module