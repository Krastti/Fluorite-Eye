# Fluorite-Eye

## Релизы

GitHub Actions собирает автономные версии для Windows x64, Linux x64,
macOS x64 (Intel) и macOS arm64 (Apple Silicon). .NET включён в архивы;
интерпретатор MiniLang устанавливается отдельно и выбирается в IDE.

Для публикации стабильного релиза отправьте тег формата `v1.2.3`:

```sh
git tag v1.2.3
git push origin v1.2.3
```

Повторный запуск: Actions → Release → Run workflow → укажите существующий тег.
Релиз публикуется после успешной сборки всех платформ; сайт автоматически
находит архивы по `win-x64`, `linux-x64`, `osx-x64` и `osx-arm64` в именах.

Windows: распакуйте ZIP и запустите `Fluorite-Eye.exe`.
Linux: распакуйте tar.gz и запустите `./Fluorite-Eye` в графической сессии;
нужны системные библиотеки X11, fontconfig и OpenGL.
macOS: распакуйте tar.gz и откройте `Fluorite Eye.app`.
Сборки macOS подписаны ad-hoc, без Developer ID и нотариализации Apple.
Контрольные суммы архивов находятся в `SHA256SUMS.txt`.
