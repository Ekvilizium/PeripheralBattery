# HeadsetControl 4.3.0

У цій папці міститься оригінальний випуск HeadsetControl для Windows x86-64 від Denis Arnst та інших авторів. HeadsetControl поширюється за GNU GPL версії 3. [Текст ліцензії](LICENSE)

- [Офіційний випуск HeadsetControl 4.3.0](https://github.com/Sapd/HeadsetControl/releases/tag/4.3.0)
- [Вихідний код і збирання версії 4.3.0](https://github.com/Sapd/HeadsetControl/tree/4.3.0)
- SHA-256 виконуваного файла `e371da043710ddb8fc70af77f2ccad1cd03f8c6f49ba423e08764ad7a94a3c40`

Папка `source` містить архів вихідного коду HeadsetControl і вихідний код статично скомпонованих залежностей HIDAPI 0.15.0 і getopt-win 2.42.0. Їхні ліцензії містяться у відповідних архівах. До комплекту також входять метадані портів vcpkg і латка для збирання статичної версії у Windows.

У збиранні використовуються ревізія vcpkg `9e593bb`, профіль CMake `windows-msvc` і триплет `x64-windows-static`. Інструкції та скрипти містяться в оригінальному архіві вихідного коду, зокрема у `.github/workflows/build-artifacts.yml` і `CMakePresets.json`. [Ревізія vcpkg](https://github.com/microsoft/vcpkg/tree/9e593bb18ea69cc5095e012465dcd675a822ed0d)
