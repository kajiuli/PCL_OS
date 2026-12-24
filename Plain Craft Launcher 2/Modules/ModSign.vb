Imports System.IO
Imports System.Collections.Generic
Imports System.Text
Imports System.Diagnostics
Imports System.Security.Cryptography.X509Certificates

''' <summary>
''' 开发者功能：用本机证书（YubiKey 的 PIV 证书等）给 exe 做 Authenticode 签名。
''' 签名交给 Windows 自带的 Set-AuthenticodeSignature，硬件证书会自己弹 PIN 框。
''' </summary>
Friend Module ModSign

    ''' <summary>时间戳服务器，第一个连不上就换第二个。</summary>
    Private Const TimestampPrimary As String = "http://timestamp.digicert.com"
    Private Const TimestampBackup As String = "http://timestamp.sectigo.com"

    ''' <summary>
    ''' 选一个 exe、选一张证书，然后签名。
    ''' </summary>
    Friend Sub SignInteractive()
        If Not ModGithub.GithubDeveloper Then
            Hint("先点「我是开发者」完成 GitHub 验证", HintType.Red)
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

        '2. 正在运行的启动器改不了，就先复制一份出来签副本
        Dim IsCopy As Boolean = False
        If CurrentExe <> "" AndAlso String.Equals(Path.GetFullPath(Target), Path.GetFullPath(CurrentExe), StringComparison.OrdinalIgnoreCase) Then
            Dim CopyPath As String = Path.Combine(Path.GetDirectoryName(Target),
                                                  Path.GetFileNameWithoutExtension(Target) & "_signed.exe")
            Try
                File.Copy(Target, CopyPath, True)
            Catch
                CopyPath = Path.Combine(Path.GetTempPath(), Path.GetFileNameWithoutExtension(Target) & "_signed.exe")
                Try
                    File.Copy(Target, CopyPath, True)
                Catch ex As Exception
                    Hint("复制失败：" & ex.Message, HintType.Red)
                    Return
                End Try
            End Try
            Target = CopyPath
            IsCopy = True
        End If

        '3. 列出带私钥的证书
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
        If Certs.Count = 0 Then
            Hint("没找到带私钥的代码签名证书。请先把证书装进「当前用户 → 个人」证书存储（YubiKey 用 PIV 槽 9c）。", HintType.Red)
            Return
        End If

        '4. 选证书
        Dim Choices As New List(Of IMyRadio)
        For Each Item As X509Certificate2 In Certs
            Choices.Add(New MyRadioBox With {
                .Text = CertTitle(Item),
                .Checked = (Choices.Count = 0)
            })
        Next
        Dim Selected As Integer? = MyMsgBoxSelect(Choices, "选择签名证书", "签名", "取消")
        If Selected Is Nothing Then Return
        Dim Picked As X509Certificate2 = Certs(Selected.Value)

        '5. 后台签名
        Hint("正在签名：" & Path.GetFileName(Target), HintType.Blue)
        RunInThread(
            Sub()
                Dim Result As String = DoSign(Target, Picked.Thumbprint)
                RunInUi(Sub()
                            If Result = "" Then
                                Hint("签名完成：" & Path.GetFileName(Target) & "（签名者 " & Picked.GetNameInfo(X509NameType.SimpleName, False) & "，已加时间戳）", HintType.Green)
                                If IsCopy Then Hint("签的是副本：" & Target, HintType.Blue)
                            Else
                                Hint("签名失败：" & Result, HintType.Red)
                            End If
                        End Sub)
            End Sub)
    End Sub

    ''' <summary>证书在列表里显示的名字：名称 — 到期 — 指纹前 8 位。</summary>
    Private Function CertTitle(Cert As X509Certificate2) As String
        Dim Name As String = Cert.GetNameInfo(X509NameType.SimpleName, False)
        If Name = "" Then Name = Cert.Subject
        Dim Finger As String = If(Cert.Thumbprint Is Nothing, "", Cert.Thumbprint)
        If Finger.Length > 8 Then Finger = Finger.Substring(0, 8)
        Return Name & " — 到期 " & Cert.NotAfter.ToString("yyyy-MM-dd") & " — 指纹 " & Finger
    End Function

    ''' <summary>
    ''' 真正签名，成功返回空字符串，失败返回原因。
    ''' </summary>
    Private Function DoSign(Target As String, Thumbprint As String) As String
        Dim Work As String = Path.Combine(Path.GetTempPath(), "PCLSign_" & Guid.NewGuid().ToString("N"))
        Dim ScriptPath As String = Work & ".ps1"
        Dim ResultPath As String = Work & ".txt"
        Try
            Directory.CreateDirectory(Work)
            Dim Script As New StringBuilder()
            Script.AppendLine("$ErrorActionPreference = 'Stop'")
            Script.AppendLine("$out = '" & Escape(ResultPath) & "'")
            Script.AppendLine("try {")
            Script.AppendLine("  $file = '" & Escape(Target) & "'")
            Script.AppendLine("  $cert = Get-Item -Path 'Cert:\CurrentUser\My\" & Escape(Thumbprint) & "'")
            Script.AppendLine("  $r = Set-AuthenticodeSignature -FilePath $file -Certificate $cert -TimestampServer '" & TimestampPrimary & "' -HashAlgorithm SHA256")
            Script.AppendLine("  if ($r.Status -ne 'Valid') {")
            Script.AppendLine("    $r = Set-AuthenticodeSignature -FilePath $file -Certificate $cert -TimestampServer '" & TimestampBackup & "' -HashAlgorithm SHA256")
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
                If Directory.Exists(Work) Then Directory.Delete(Work, True)
            Catch
            End Try
        End Try
    End Function

    ''' <summary>PowerShell 单引号字符串里的转义：单引号写两遍。</summary>
    Private Function Escape(Value As String) As String
        Return Value.Replace("'", "''")
    End Function

End Module
