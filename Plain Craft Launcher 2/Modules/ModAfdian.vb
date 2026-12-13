Imports System.Net
Imports System.Text
Imports Newtonsoft.Json.Linq

''' <summary>
''' 爱发电 OAuth2 授权：登录爱发电账号 → 校验是否赞助 → 解锁主题颜色等功能。
''' 开放平台接口还在申请中，申请通过后只需填写下面四个常量，其余逻辑不用动。
''' </summary>
Friend Module ModAfdian

#Region "配置"

    '===== 待填：爱发电开放平台审核通过后填写这几项 =====
    '应用 Client ID
    Friend Const AfdianClientId As String = ""
    '应用 Client Secret（不要外泄，注意这是反编译可见的）
    Friend Const AfdianClientSecret As String = ""
    '回调地址：登记在爱发电后台的 https 地址，必须与之完全一致
    Friend Const AfdianRedirectUri As String = "https://pcl.57016298.xyz/oauth/afdian/callback"
    '本地接收端口：上面的中转页收到 code 后会跳到这里，启动器在此监听
    Private Const AfdianLocalCallback As String = "http://127.0.0.1:28123/afdian/callback"
    '申请到的权限范围
    Private Const AfdianScope As String = "basic"
    '===================================================

    Private Const AfdianAuthUrl As String = "https://afdian.com/oauth2/authorize"
    Private Const AfdianTokenUrl As String = "https://afdian.com/api/oauth2/access_token"
    Private Const AfdianUserUrl As String = "https://afdian.com/api/oauth2/user"
    '赞助主页，未配置时点解锁按钮先跳这里
    Friend Const AfdianSponsorUrl As String = "https://afdian.com/a/kajiuli"

    ''' <summary>是否已经填好了应用信息。</summary>
    Friend ReadOnly Property AfdianConfigured As Boolean
        Get
            Return AfdianClientId <> "" AndAlso AfdianClientSecret <> ""
        End Get
    End Property

#End Region

#Region "授权状态"

    ''' <summary>主题颜色是否可用：赞助解锁，或者通过 GitHub 验证为仓库开发者。</summary>
    Friend ReadOnly Property ThemeUnlocked As Boolean
        Get
            Return DonationUnlocked OrElse GithubDeveloper
        End Get
    End Property

    Private Const TokenKey As String = "SecretAfdianToken"
    Private Const UnlockKey As String = "SecretAfdianUnlocked"

    ''' <summary>是否已经通过爱发电赞助解锁。</summary>
    Friend ReadOnly Property DonationUnlocked As Boolean
        Get
            Return Settings.Get(Of Boolean)(UnlockKey)
        End Get
    End Property

    Friend ReadOnly Property AfdianToken As String
        Get
            Return Settings.Get(Of String)(TokenKey)
        End Get
    End Property

#End Region

#Region "授权流程"

    ''' <summary>
    ''' 走一遍 OAuth2 授权码流程：打开浏览器 → 本地监听回调 → 换 token → 校验赞助。
    ''' 阻塞调用，请放在后台线程里。
    ''' </summary>
    Friend Sub AfdianStartAuth()
        If Not AfdianConfigured Then
            MyMsgBox("爱发电授权还在申请中，作者配置好以后就能用了。" & vbCrLf &
                     "这段时间可以直接点「支持 PCL OS 开发！」去爱发电页面。", "暂时不可用", IsWarn:=True)
            OpenWebsite(AfdianSponsorUrl)
            Return
        End If
        Dim listener As New HttpListener()
        Try
            Dim callback As String = AfdianLocalCallback.TrimEnd("/") & "/"
            listener.Prefixes.Add(callback)
            listener.Start()
            Dim state As String = Guid.NewGuid().ToString("N")
            Dim authUrl As String =
                $"{AfdianAuthUrl}?client_id={Uri.EscapeDataString(AfdianClientId)}" &
                $"&redirect_uri={Uri.EscapeDataString(AfdianRedirectUri)}" &
                $"&response_type=code&scope={Uri.EscapeDataString(AfdianScope)}&state={state}"
            OpenWebsite(authUrl)
            Hint("请在浏览器中完成爱发电登录", HintType.Blue)

            '等浏览器回调（最多等 5 分钟）
            Dim context As HttpListenerContext = WaitCallback(listener, 1000 * 60 * 5)
            If context Is Nothing Then
                Hint("等太久啦，授权已取消", HintType.Red)
                Return
            End If
            Dim query As System.Collections.Specialized.NameValueCollection = context.Request.QueryString
            Dim code As String = query("code")
            Dim returnedState As String = query("state")
            WriteCallbackPage(context, If(code = "", "授权失败，请回到启动器重试。", "授权成功，可以关掉这个页面了。"))

            If code = "" Then
                Hint("爱发电授权没有拿到 code，请重试", HintType.Red)
                Return
            End If
            If returnedState <> state Then
                Hint("授权状态校验失败，为安全起见已中止", HintType.Red)
                Return
            End If

            Dim token As String = AfdianExchangeToken(code)
            If token = "" Then
                Hint("换取访问令牌失败，请稍后重试", HintType.Red)
                Return
            End If
            Settings.Set(TokenKey, token)

            If AfdianCheckSponsor(token) Then
                Settings.Set(UnlockKey, True)
                Hint("感谢支持！主题颜色已解锁", HintType.Green)
            Else
                Settings.Set(UnlockKey, False)
                Hint("这个爱发电账号还没有赞助记录", HintType.Red)
            End If
        Catch ex As Exception
            Logger.Warn(ex, "爱发电授权失败")
            Hint("爱发电授权失败：" & ex.Message, HintType.Red)
        Finally
            Try
                listener.Stop()
                listener.Close()
            Catch
                '忽略
            End Try
        End Try
    End Sub

    Private Function WaitCallback(listener As HttpListener, TimeoutMs As Integer) As HttpListenerContext
        Dim task As Task(Of HttpListenerContext) = listener.GetContextAsync()
        If Not task.Wait(TimeoutMs) Then Return Nothing
        Return task.Result
    End Function

    Private Sub WriteCallbackPage(context As HttpListenerContext, Message As String)
        Try
            Dim html As String =
                "<!doctype html><meta charset=""utf-8""><title>PCL OS</title>" &
                "<body style=""font-family:Microsoft YaHei;padding:60px;text-align:center;color:#333"">" &
                $"<h2>{Message}</h2><p>PCL OS</p></body>"
            Dim bytes As Byte() = Encoding.UTF8.GetBytes(html)
            context.Response.ContentType = "text/html; charset=utf-8"
            context.Response.ContentLength64 = bytes.Length
            context.Response.OutputStream.Write(bytes, 0, bytes.Length)
            context.Response.OutputStream.Close()
        Catch
            '浏览器提前断开就忽略
        End Try
    End Sub

    ''' <summary>用授权码换取访问令牌，失败返回空字符串。</summary>
    Private Function AfdianExchangeToken(code As String) As String
        Try
            Dim body As String =
                $"client_id={Uri.EscapeDataString(AfdianClientId)}" &
                $"&client_secret={Uri.EscapeDataString(AfdianClientSecret)}" &
                $"&grant_type=authorization_code" &
                $"&code={Uri.EscapeDataString(code)}" &
                $"&redirect_uri={Uri.EscapeDataString(AfdianRedirectUri)}"
            Dim result As String = NetRequestByClientRetry(AfdianTokenUrl, HttpMethod.Post, Content:=body,
                                                          ContentType:="application/x-www-form-urlencoded", RequireJson:=True)
            Dim json As JObject = JObject.Parse(result)
            Return If(json("access_token")?.ToString(), "")
        Catch ex As Exception
            Logger.Warn(ex, "换取爱发电访问令牌失败")
            Return ""
        End Try
    End Function

    ''' <summary>
    ''' 判断该账号是否赞助过。
    ''' TODO 爱发电开放平台的赞助态字段（审核通过后按接口文档改这一处即可）。
    ''' </summary>
    Private Function AfdianCheckSponsor(token As String) As Boolean
        Try
            Dim url As String = $"{AfdianUserUrl}?access_token={Uri.EscapeDataString(token)}"
            Dim result As String = NetRequestByClientRetry(url, RequireJson:=True)
            Dim json As JObject = JObject.Parse(result)
            '接口返回的赞助状态字段名待确认，常见为 is_sponsor / sponsor / is_sponsoring
            For Each key In {"is_sponsor", "is_sponsoring", "sponsor"}
                Dim value = json(key)
                If value IsNot Nothing AndAlso value.Type = JTokenType.Boolean Then Return value.Value(Of Boolean)()
            Next
            Logger.Info($"爱发电用户信息：{result}")
            Return False
        Catch ex As Exception
            Logger.Warn(ex, "查询爱发电赞助状态失败")
            Return False
        End Try
    End Function

    ''' <summary>
    ''' 启动时静默复验一次：令牌失效就取消解锁，避免手动改注册表蒙混过关。
    ''' </summary>
    Friend Sub AfdianRefreshUnlock()
        If Not AfdianConfigured Then Return
        If AfdianToken = "" Then Return
        RunInThread(Sub()
                        If Not AfdianCheckSponsor(AfdianToken) Then
                            Settings.Set(UnlockKey, False)
                            Logger.Info("爱发电授权已失效，主题解锁状态已取消")
                        End If
                    End Sub)
    End Sub

    ''' <summary>退出登录，清掉本地令牌与解锁标记。</summary>
    Friend Sub AfdianSignOut()
        Settings.Set(TokenKey, "")
        Settings.Set(UnlockKey, False)
        Hint("已退出爱发电账号", HintType.Blue)
    End Sub

#End Region

End Module