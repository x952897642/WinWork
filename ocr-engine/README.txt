# Umi-OCR 内置引擎目录

将 Umi-OCR 便携版（Portable）的所有文件解压到本目录下，
使发票助手可以在无需用户手动安装/启动的情况下直接使用。

下载地址：https://github.com/hiroi-sora/Umi-OCR/releases
请下载 Portable（便携版）压缩包，解压后将内容放到此目录，
确保本目录下直接存在 Umi-OCR.exe。

目录结构示例：
  vendor/
    umi-ocr/
      Umi-OCR.exe      <-- 主程序
      PaddleOCR/       <-- OCR 引擎
      plugins/         <-- 插件目录（含 HTTP 接口插件）
      ...

注意：
- 便携版无需安装，直接运行即可。
- 首次启动时 Umi-OCR 会自动加载模型，请等待约 10-20 秒。
- 本目录下的文件不会被 git 跟踪（已加入 .gitignore），
  请每位开发者/部署环境自行放置。
