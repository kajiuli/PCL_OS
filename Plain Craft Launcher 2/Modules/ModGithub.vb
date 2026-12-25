Imports Newtonsoft.Json.Linq

''' <summary>
''' GitHub App 的 Device Flow 登录：只验证身份与仓库权限，不涉及任何用户数据上传。
''' 用途是判断当前用户是不是 PCL_OS 仓库的开发者（有推送权限）。
''' </summary>
Friend Module ModGithub

#Region "配置"

    'GitHub App 的 Client ID（可公开，Device Flow 不需要 Client Secret）
    Friend Const GithubClientId As String = "Iv23lipGhTWfL5I7og3A"
    'GitHub App 的 App ID，仅用于日志与排查
    Friend Const GithubAppId As String = "6189781"
    '用于校验开发者权限的仓库
    Friend Const GithubRepo As String = "kajiuli/PCL_OS"

    Private Const DeviceCodeUrl As String = "https://github.com/login/device/code"
    Private Const AccessTokenUrl As String = "https://github.com/login/oauth/access_token"
    Private Const ApiUserUrl As String = "https://api.github.com/user"
    Private Const ApiReposUrl As String = "https://api.github.com/repos/"

#End Region

#Region "状态"

    Private Const TokenKey As String = "SecretGithubToken"
    Private Const DeveloperKey As String = "SecretGithubDeveloper"
    '本机 YubiKey 挑战签名通过的标记，和 GitHub 那条并列，任一为真都算开发者
    Private Const YubiDeveloperKey As String = "SecretYubiDeveloper"

    ''' <summary>当前是否已确认是开发者：GitHub 仓库权限通过，或本机 YubiKey 挑战签名通过。</summary>
    Friend ReadOnly Property GithubDeveloper As Boolean
        Get
            Return YubikeyDeveloper OrElse Settings.Get(Of Boolean)(DeveloperKey)
        End Get
    End Property

    ''' <summary>是不是靠本机 YubiKey 验证成为开发者的，界面按这个显示身份来源。</summary>
    Friend ReadOnly Property YubikeyDeveloper As Boolean
        Get
            Return Settings.Get(Of Boolean)(YubiDeveloperKey)
        End Get
    End Property

    ''' <summary>记下 YubiKey 验证结果（True 通过 / False 失效）。</summary>
    Friend Sub SetYubikeyDeveloper(Value As Boolean)
        Settings.Set(YubiDeveloperKey, Value)
    End Sub

    Friend ReadOnly Property GithubToken As String
        Get
            Return Settings.Get(Of String)(TokenKey)
        End Get
    End Property

#End Region

#Region "登录流程"

    ''' <summary>
    ''' 走一遍 Device Flow：申请设备码 → 弹码让用户去网页输入 → 轮询拿 token → 校验仓库权限。
    ''' 阻塞调用，请放在后台线程里。
    ''' </summary>
    Friend Sub GithubStartDeviceAuth()
        Logger.Info("开始 GitHub 开发者验证")
        Try
            Dim device As JObject = GithubRequestDeviceCode()
            Logger.Info($"GitHub 设备码申请{(If(device Is Nothing, "失败", "完成"))}")
            If device Is Nothing Then
                Hint("无法连接 GitHub，请检查网络后重试", HintType.Red)
                Return
            End If

            Dim userCode As String = device("user_code")?.ToString()
            Dim deviceCode As String = device("device_code")?.ToString()
            Dim verifyUrl As String = If(device("verification_uri")?.ToString(), "https://github.com/login/device")
            Dim interval As Integer = 5
            Dim expiresIn As Integer = 900
            If device("interval") IsNot Nothing Then interval = CInt(device("interval"))
            If device("expires_in") IsNot Nothing Then expiresIn = CInt(device("expires_in"))

            ClipboardSet(userCode, False)
            OpenWebsite(verifyUrl)
            RunInUi(Sub() MyMsgBox($"1. 浏览器里已经打开了 GitHub 授权页面{If(verifyUrl = "", "", "（" & verifyUrl & "）")}" & vbCrLf &
                     $"2. 输入这个码：{userCode}（已复制到剪贴板）" & vbCrLf &
                     "3. 确认授权后回到启动器，这里会自动继续。", "GitHub 开发者登录"))

            Dim token As String = GithubPollToken(deviceCode, interval, expiresIn)
            If token = "" Then
                Hint("GitHub 登录没有完成，可以重新试一次", HintType.Red)
                Return
            End If
            Settings.Set(TokenKey, token)

            Dim login As String = GithubGetLogin(token)
            If login = "" Then
                Hint("没能读取 GitHub 账号信息，登录可能已失效", HintType.Red)
                Return
            End If

            If GithubCheckDeveloper(token) Then
                Settings.Set(DeveloperKey, True)
                ModAfdian.RefreshSkin3DGate()
                Hint($"{login} 已通过开发者验证", HintType.Green)
            Else
                Settings.Set(DeveloperKey, False)
                Hint($"{login} 对 {GithubRepo} 没有推送权限", HintType.Red)
            End If
        Catch ex As Exception
            Logger.Warn(ex, "GitHub 开发者登录失败")
            Hint("GitHub 登录失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Function GithubRequestDeviceCode() As JObject
        Try
            Dim body As String = "client_id=" & Uri.EscapeDataString(GithubClientId)
            Dim result As String = NetRequestByClient(DeviceCodeUrl, HttpMethod.Post, Content:=body,
                                                     ContentType:="application/x-www-form-urlencoded",
                                                     Accept:="application/json", RequireJson:=True)
            Return JObject.Parse(result)
        Catch ex As Exception
            Logger.Warn(ex, "申请 GitHub 设备码失败")
            Return Nothing
        End Try
    End Function

    ''' <summary>轮询换取 access_token，失败返回空字符串。</summary>
    Private Function GithubPollToken(deviceCode As String, interval As Integer, expiresIn As Integer) As String
        Dim startTime As Long = GetTimeMs()
        Do
            Thread.Sleep(Math.Max(interval, 5) * 1000)
            If GetTimeMs() - startTime > expiresIn * 1000 Then Return ""
            Try
                Dim body As String =
                    "client_id=" & Uri.EscapeDataString(GithubClientId) &
                    "&device_code=" & Uri.EscapeDataString(deviceCode) &
                    "&grant_type=urn:ietf:params:oauth:grant-type:device_code"
                Dim result As String = NetRequestByClient(AccessTokenUrl, HttpMethod.Post, Content:=body,
                                                          ContentType:="application/x-www-form-urlencoded",
                                                          Accept:="application/json", RequireJson:=True)
                Dim json As JObject = JObject.Parse(result)
                Dim token As String = json("access_token")?.ToString()
                If Not String.IsNullOrEmpty(token) Then Return token
                Select Case json("error")?.ToString()
                    Case "authorization_pending"
                        '用户还没点确认，继续等
                    Case "slow_down"
                        interval += 5
                    Case "expired_token", "access_denied", "unsupported_grant_type", "incorrect_client_credentials"
                        Return ""
                End Select
            Catch ex As Exception
                Logger.Warn(ex, "轮询 GitHub 授权状态失败")
            End Try
        Loop
    End Function

    Private Function GithubGetLogin(token As String) As String
        Try
            Dim result As String = NetRequestByClient(ApiUserUrl, Accept:="application/vnd.github+json",
                                                      Headers:={{"Authorization", "Bearer " & token}}, RequireJson:=True)
            Return If(JObject.Parse(result)("login")?.ToString(), "")
        Catch ex As Exception
            Logger.Warn(ex, "读取 GitHub 账号信息失败")
            Return ""
        End Try
    End Function

    ''' <summary>
    ''' 查仓库权限对象：admin / maintain / push 任意为真，就说明有推送权限，视为开发者。
    ''' 返回 False 也可能是 App 没有装到这个仓库（接口会 404），日志里能看出来。
    ''' </summary>
    Friend Function GithubCheckDeveloper(token As String) As Boolean
        Try
            Dim result As String = NetRequestByClient(ApiReposUrl & GithubRepo, Accept:="application/vnd.github+json",
                                                      Headers:={{"Authorization", "Bearer " & token}}, RequireJson:=True)
            Dim permissions = JObject.Parse(result)("permissions")
            If permissions Is Nothing Then Return False
            Return PermissionTrue(permissions, "admin") OrElse
                   PermissionTrue(permissions, "maintain") OrElse
                   PermissionTrue(permissions, "push")
        Catch ex As Exception
            Logger.Warn(ex, $"查询 {GithubRepo} 权限失败，可能是 GitHub App 没有安装到这个仓库")
            Return False
        End Try
    End Function

    Private Function PermissionTrue(permissions As JToken, name As String) As Boolean
        Dim value = permissions(name)
        If value Is Nothing OrElse value.Type <> JTokenType.Boolean Then Return False
        Return value.Value(Of Boolean)()
    End Function

    ''' <summary>启动时静默复验一次，权限被收回就取消开发者标记。</summary>
    Friend Sub GithubRefreshDeveloper()
        If GithubToken = "" Then Return
        RunInThread(Sub()
                        If Not GithubCheckDeveloper(GithubToken) Then
                            Settings.Set(DeveloperKey, False)
                            ModAfdian.RefreshSkin3DGate()
                        End If
                    End Sub)
    End Sub

    Friend Sub GithubSignOut()
        Settings.Set(TokenKey, "")
        Settings.Set(DeveloperKey, False)
        'YubiKey 那条也一起清掉，退出就是彻底退出
        Settings.Set(YubiDeveloperKey, False)
        ModAfdian.RefreshSkin3DGate()
        Hint("已退出开发者身份", HintType.Blue)
    End Sub

#End Region

End Module