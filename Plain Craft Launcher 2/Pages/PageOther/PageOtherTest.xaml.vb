Public Class PageOtherTest

    '百宝箱已从界面移除，这里只保留内部仍在调用的空实现

    Public Shared Sub StartCustomDownload(Url As String, FileName As String, Optional Folder As String = Nothing)
    End Sub
    Public Shared Sub Jrrp()
    End Sub
    Public Shared Sub RubbishClear()
    End Sub
    Public Shared Sub MemoryOptimize(ShowHint As Boolean)
    End Sub
    Public Shared Sub MemoryOptimizeInternal(ShowHint As Boolean)
    End Sub
    Public Shared Function GetRandomCave() As String
        Return "你发现了一个彩蛋，不过这里其实什么都没有……"
    End Function
    Public Shared Function GetRandomHint() As String
        Dim hints As String() = {
            "按下 F11 可以让游戏窗口全屏，按 Esc 可以取消。",
            "在 设置 → 个性化 里可以切换主题颜色和背景。",
            "启动器会在启动前检查同步源，缺文件会先补齐。",
            "游戏崩溃时可以在 设置 → 其他 里导出诊断报告。",
            "右键版本可以快速打开游戏文件夹。",
            "在 同步 页点「立即同步」，可以把服务器资源提前下载好。"}
        Return hints(New Random().Next(hints.Length))
    End Function
    Public Shared Function GetRandomPresetHint() As String
        Return GetRandomHint()
    End Function

End Class
