[README.md](https://github.com/user-attachments/files/31513203/README.md)
# GoogleVoicePlugin

YMM4 / YMM4 Lite用のGoogle翻訳TTS音声プラグインです。

## ビルド

`Directory.Build.props` は、ワークスペース内のYMM4本体を参照するよう設定済みです。

```powershell
dotnet build .\GoogleVoicePlugin.csproj -c Debug
dotnet build .\GoogleVoicePlugin.csproj -c Release
```

ビルド後、DLLはYMM4の `user\plugin\GoogleVoicePlugin` にコピーされます。Releaseでは `bin\Release\...\GoogleVoicePlugin.ymme` も生成されます。

## 注意

Google翻訳の非公式 `translate_tts` エンドポイントを使用します。公式のGoogle Cloud Text-to-Speech APIではありません。エンドポイントの仕様変更、アクセス制限、Googleの利用規約が適用される可能性があります。

話速は取得音声のサンプルレートを変更して反映する簡易方式です。話速を標準以外にするとWAV形式で出力されます。
