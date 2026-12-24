Imports System.IO
Imports System.Collections.Generic
Imports System.Collections.ObjectModel
Imports System.Text
Imports System.Diagnostics
Imports System.Security.Cryptography
Imports System.Security.Cryptography.X509Certificates

''' <summary>
''' 开发者功能：用本机证书（YubiKey 的 PIV 证书等）给 exe 做 Authenticode 签名。
''' 签名交给 Windows 自带的 Set-AuthenticodeSignature，硬件证书会自己弹 PIN 框。
''' </summary>
Friend Module ModSign

    Private Const TimestampPrimary As String = "http://timestamp.digicert.com"
    Private Const TimestampBackup As String = "http://timestamp.sectigo.com"

    ''' <summary>选一个 exe、选一张证书，然后签名。</summary>
    Friend Sub SignInteractive()
        If Not ModGithub.GithubDeveloper Then
            Hint("先通过「关于 → 我是开发者」完成 GitHub 验证", HintType.Red)
            Return
        End If

        '1. 选要签名的文件
        Dim CurrentExe As String = ""
        Try
            CurrentExe = Process.GetCurrentProcess().MainModule.FileName
        Catch
        End Try
        Dim Dialog As New Microsoft.Win32.OpenFileDialog With {
            .Title = "选择要签名的 exe",
            .Filter = "可执行文件(*.exe)|*.exe",
            .CheckFileExists = True
        }
        Try
            If CurrentExe <> "" Then Dialog.InitialDirectory = Path.GetDirectoryName(CurrentExe)
        Catch
        End Try
        If Dialog.ShowDialog() <> True Then Return
        Dim Target As String = Dialog.FileName

        '2. 列证书：优先只列挂在硬件令牌上的（YubiKey 这类），一张都没有才退回普通证书
        Dim Certs As New List(Of X509Certificate2)
        Dim Store As New X509Store(StoreName.My, StoreLocation.CurrentUser)
        Try
            Store.Open(OpenFlags.ReadOnly)
            For Each Item As X509Certificate2 In Store.Certificates
                If Item.HasPrivateKey AndAlso Item.NotAfter > DateTime.Now Then Certs.Add(Item)
            Next
        Catch ex As Exception
            Hint("读取证书失败：" & ex.Message, HintType.Red)
            Return
        Finally
            Store.Close()
        End Try
        Dim TokenCerts As New List(Of X509Certificate2)
        For Each Item As X509Certificate2 In Certs
            If IsTokenCert(Item) Then TokenCerts.Add(Item)
        Next
        If TokenCerts.Count > 0 Then Certs = TokenCerts
        If Certs.Count = 0 Then
            Hint("没找到能签名的证书。请把代码签名证书装进「当前用户 → 个人」证书存储（YubiKey 用 PIV 槽 9c）。", HintType.Red)
            Return
        End If

        '3. 选证书：默认选中上次用过的证书，找不到才退回第一张
        Dim LastThumb As String = Settings.Get("SecretSignCertThumb")
        Dim DefaultIndex As Integer = 0
        If Not String.IsNullOrWhiteSpace(LastThumb) Then
            For i = 0 To Certs.Count - 1
                If String.Equals(Certs(i).Thumbprint, LastThumb, StringComparison.OrdinalIgnoreCase) Then
                    DefaultIndex = i
                    Exit For
                End If
            Next
        End If
        Dim Choices As New List(Of IMyRadio)
        For i = 0 To Certs.Count - 1
            Dim Item As X509Certificate2 = Certs(i)
            Choices.Add(New MyRadioBox With {
                .Text = CertTitle(Item),
                .Checked = (i = DefaultIndex)
            })
        Next
        Dim Selected As Integer? = MyMsgBoxSelect(Choices, "选择签名证书", "签名", "取消")
        If Selected Is Nothing Then Return
        Dim Picked As X509Certificate2 = Certs(Selected.Value)
        '记住这次的选择，下次直接默认它
        Settings.Set("SecretSignCertThumb", Picked.Thumbprint)

        '4. 正在运行的启动器自己改不了：复制成带版本号的副本，直接签副本（不用等它退出）
        Dim SignTarget As String = Target
        Dim IsCopy As Boolean = False
        If CurrentExe <> "" AndAlso String.Equals(Path.GetFullPath(Target), Path.GetFullPath(CurrentExe), StringComparison.OrdinalIgnoreCase) Then
            '副本名里的版本号可以自己填，默认跟当前启动器一致
            Dim InputVersion As String = MyMsgBoxInput("签名副本版本",
                "副本文件名用哪个版本号？只影响文件名，默认与当前启动器一致。",
                VersionBaseName,
                New Collection(Of Validate) From {New ValidateRegex("^\d+(\.\d+){0,3}(-[0-9A-Za-z\.]+)?$", "版本号只能由数字和点组成，例如 0.0.6 或 1.2.0")})
            If String.IsNullOrWhiteSpace(InputVersion) Then Return
            Dim CopyVersion As String = InputVersion.Trim()
            Dim CopyName As String = Path.GetFileNameWithoutExtension(Target) & "_" & CopyVersion & ".exe"
            Dim CopyPath As String = Path.Combine(Path.GetDirectoryName(Target), CopyName)
            If String.Equals(Path.GetFullPath(CopyPath), Path.GetFullPath(Target), StringComparison.OrdinalIgnoreCase) Then
                CopyPath = Path.Combine(Path.GetDirectoryName(Target), Path.GetFileNameWithoutExtension(Target) & "_" & CopyVersion & "_signed.exe")
            End If
            Try
                File.Copy(Target, CopyPath, True)
            Catch ex As Exception
                Hint("复制副本失败：" & ex.Message, HintType.Red)
                Return
            End Try
            SignTarget = CopyPath
            IsCopy = True
        End If

        '5. 后台签名
        Hint("正在签名：" & Path.GetFileName(SignTarget), HintType.Blue)
        RunInThread(
            Sub()
                Dim Result As String = DoSign(SignTarget, Picked.Thumbprint)
                RunInUi(Sub()
                            If Result = "" Then
                                Dim Tip As String = "签名完成：" & Path.GetFileName(SignTarget) & "（签名者 " & Picked.GetNameInfo(X509NameType.SimpleName, False) & "，已加时间戳）"
                                If IsCopy Then Tip &= "，原启动器未改动"
                                Hint(Tip, HintType.Green)
                            Else
                                Hint("签名失败：" & Result, HintType.Red)
                            End If
                        End Sub)
            End Sub)
    End Sub

    ''' <summary>证书是不是挂在硬件令牌上（YubiKey 的 PIV 证书走智能卡密钥库）。</summary>
    Private Function IsTokenCert(Cert As X509Certificate2) As Boolean
        Try
            Dim Rsa As RSACryptoServiceProvider = TryCast(Cert.PrivateKey, RSACryptoServiceProvider)
            If Rsa IsNot Nothing Then Return Rsa.CspKeyContainerInfo.HardwareDevice
        Catch
        End Try
        Try
            Dim Cng As RSACng = TryCast(Cert.GetRSAPrivateKey(), RSACng)
            If Cng IsNot Nothing AndAlso IsSmartCardProvider(Cng.Key.Provider.Provider) Then Return True
        Catch
        End Try
        Try
            Dim Ec As ECDsaCng = TryCast(Cert.GetECDsaPrivateKey(), ECDsaCng)
            If Ec IsNot Nothing AndAlso IsSmartCardProvider(Ec.Key.Provider.Provider) Then Return True
        Catch
        End Try
        Return False
    End Function

    Private Function IsSmartCardProvider(Provider As String) As Boolean
        If Provider Is Nothing Then Return False
        Return Provider.IndexOf("Smart Card", StringComparison.OrdinalIgnoreCase) >= 0
    End Function

    ''' <summary>证书在列表里显示的名字：名称 — 到期 — 指纹前 8 位。</summary>
    Private Function CertTitle(Cert As X509Certificate2) As String
        Dim Name As String = Cert.GetNameInfo(X509NameType.SimpleName, False)
        If Name Is Nothing OrElse Name = "" Then Name = Cert.Subject
        Dim Finger As String = If(Cert.Thumbprint, "")
        If Finger.Length > 8 Then Finger = Finger.Substring(0, 8)
        Return Name & " — 到期 " & Cert.NotAfter.ToString("yyyy-MM-dd") & " — 指纹 " & Finger
    End Function

    ''' <summary>后台签名，成功返回空字符串，失败返回原因。</summary>
    Private Function DoSign(Target As String, Thumbprint As String) As String
        Dim ResultPath As String = Path.Combine(Path.GetTempPath(), "PCLSign_" & Guid.NewGuid().ToString("N") & ".txt")
        Dim ScriptPath As String = Path.Combine(Path.GetTempPath(), "PCLSign_" & Guid.NewGuid().ToString("N") & ".ps1")
        Try
            Dim Script As New StringBuilder()
            Script.AppendLine("$ErrorActionPreference = 'Stop'")
            Script.AppendLine("$out = '" & Escape(ResultPath) & "'")
            Script.AppendLine("try {")
            Script.AppendLine("  $cert = Get-Item -Path 'Cert:\CurrentUser\My\" & Escape(Thumbprint) & "'")
            Script.AppendLine("  $r = Set-AuthenticodeSignature -FilePath '" & Escape(Target) & "' -Certificate $cert -TimestampServer '" & TimestampPrimary & "' -HashAlgorithm SHA256")
            Script.AppendLine("  if ($r.Status -ne 'Valid') {")
            Script.AppendLine("    $r = Set-AuthenticodeSignature -FilePath '" & Escape(Target) & "' -Certificate $cert -TimestampServer '" & TimestampBackup & "' -HashAlgorithm SHA256")
            Script.AppendLine("  }")
            Script.AppendLine("  if ($r.Status -eq 'Valid') { 'OK' | Out-File -FilePath $out -Encoding UTF8 }")
            Script.AppendLine("  else { ('FAIL ' + $r.Status + ' ' + $r.StatusMessage) | Out-File -FilePath $out -Encoding UTF8 }")
            Script.AppendLine("} catch {")
            Script.AppendLine("  ('FAIL ' + $_.Exception.Message) | Out-File -FilePath $out -Encoding UTF8")
            Script.AppendLine("}")
            File.WriteAllText(ScriptPath, Script.ToString(), New UTF8Encoding(True))

            Dim Info As New ProcessStartInfo("powershell.exe",
                "-NoProfile -ExecutionPolicy Bypass -File """ & ScriptPath & """") With {
                .CreateNoWindow = True,
                .UseShellExecute = False,
                .RedirectStandardOutput = True,
                .RedirectStandardError = True
            }
            Using P As Process = Process.Start(Info)
                P.StandardOutput.ReadToEnd()
                P.StandardError.ReadToEnd()
                P.WaitForExit()
            End Using

            If Not File.Exists(ResultPath) Then Return "没拿到签名结果，可能被安全软件拦下了"
            Dim Text As String = File.ReadAllText(ResultPath, Encoding.UTF8).Trim()
            If Text.StartsWith("OK") Then Return ""
            If Text.StartsWith("FAIL") Then Return Text.Substring(4).Trim()
            Return Text
        Catch ex As Exception
            Return ex.Message
        Finally
            Try
                If File.Exists(ScriptPath) Then File.Delete(ScriptPath)
                If File.Exists(ResultPath) Then File.Delete(ResultPath)
            Catch
            End Try
        End Try
    End Function

    ''' <summary>PowerShell 单引号字符串里的转义：单引号写两遍。</summary>
    Private Function Escape(Value As String) As String
        Return Value.Replace("'", "''")
    End Function

End Module
