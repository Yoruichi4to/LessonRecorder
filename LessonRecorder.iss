; Установщик LessonRecorder (Inno Setup 6).
; Перед компиляцией соберите Release: bin\Release\LessonRecorder.exe должен существовать.

#define MyAppName "Запись на вводный урок"
#define MyAppVersion "3.0.1"
#define MyAppPublisher "Иван Доронин"
#define MyAppExeName "LessonRecorder.exe"

[Setup]
; Свой AppId — НЕ такой, как у LessonForm, иначе установщик примет программу за обновление LessonForm.
AppId={{4A1F905F-57CD-4EF9-9CA1-2D4639E7F525}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}

AppPublisherURL=https://t.me/give_pls
AppSupportURL=https://t.me/give_pls
AppUpdatesURL=https://t.me/give_pls

DefaultDirName={autopf}\LessonRecorder
DefaultGroupName={#MyAppName}

; Иконка и лицензия — из LessonForm.
SetupIconFile=app.ico
LicenseFile=license.txt

OutputDir=release
OutputBaseFilename=LessonRecorder_Setup_{#MyAppVersion}

Compression=lzma
SolidCompression=yes

ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin

UninstallDisplayIcon={app}\{#MyAppExeName}

; Не ставить, пока программа запущена (иначе exe нельзя заменить).
AppMutex=Local\LessonRecorder_SingleInstance

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"

[Files]
; Только нужные файлы — без .pdb и .xml.
Source: "bin\Release\LessonRecorder.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "bin\Release\LessonRecorder.exe.config"; DestDir: "{app}"; Flags: ignoreversion
Source: "bin\Release\Newtonsoft.Json.dll"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Запустить {#MyAppName}"; Flags: nowait postinstall skipifsilent
