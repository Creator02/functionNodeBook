const LocationRegistryKey = '{#AppRegistryKey}';

function QueryRegistryValueType(RootKey: Cardinal; Subkey, ValueName: String;
  Flags: Cardinal; var ValueType: Cardinal; Data: Integer; var DataSize: Cardinal): Integer;
  external 'RegGetValueW@advapi32.dll stdcall';
function NormalizeDirectory(Value: String): String;
var Expanded, Remaining, VariableName, VariableValue: String;
    Opening, Closing: Integer;
begin
  Value := RemoveQuotes(Trim(Value));
  StringChangeEx(Value, '/', '\', True);
  Expanded := '';
  Remaining := Value;
  Opening := Pos('%', Remaining);
  while Opening > 0 do begin
    Expanded := Expanded + Copy(Remaining, 1, Opening - 1);
    Delete(Remaining, 1, Opening);
    Closing := Pos('%', Remaining);
    if Closing = 0 then begin
      Expanded := Expanded + '%';
      break;
    end;
    VariableName := Copy(Remaining, 1, Closing - 1);
    VariableValue := GetEnv(VariableName);
    if VariableValue = '' then Expanded := Expanded + '%' + VariableName + '%'
    else Expanded := Expanded + VariableValue;
    Delete(Remaining, 1, Closing);
    Opening := Pos('%', Remaining);
  end;
  Result := Lowercase(RemoveBackslashUnlessRoot(Expanded + Remaining));
end;

function PathContainsDirectory(PathValue, Directory: String): Boolean;
var Entry, NormalizedTarget: String; Index, EntryStart: Integer;
begin
  Result := False;
  NormalizedTarget := NormalizeDirectory(Directory);
  EntryStart := 1;
  PathValue := PathValue + ';';
  for Index := 1 to Length(PathValue) do begin
    if PathValue[Index] = ';' then begin
      Entry := Copy(PathValue, EntryStart, Index - EntryStart);
      EntryStart := Index + 1;
      if NormalizeDirectory(Entry) = NormalizedTarget then begin
        Result := True;
        exit;
      end;
    end;
  end;
end;

function PathWithoutDirectory(PathValue, Directory: String): String;
var Entry, NormalizedTarget: String; Index, EntryStart: Integer; First: Boolean;
begin
  Result := '';
  First := True;
  NormalizedTarget := NormalizeDirectory(Directory);
  EntryStart := 1;
  PathValue := PathValue + ';';
  for Index := 1 to Length(PathValue) do begin
    if PathValue[Index] = ';' then begin
      Entry := Copy(PathValue, EntryStart, Index - EntryStart);
      EntryStart := Index + 1;
      if NormalizeDirectory(Entry) <> NormalizedTarget then begin
        if not First then Result := Result + ';';
        Result := Result + Entry;
        First := False;
      end;
    end;
  end;
end;

function ReadUserPath(var Value: String; var ValueType: Cardinal): Boolean;
var DataSize: Cardinal;
begin
  Value := '';
  ValueType := 2;
  if not RegValueExists(HKCU, 'Environment', 'Path') then begin
    Result := True;
    exit;
  end;
  DataSize := 0;
  Result := (QueryRegistryValueType(HKCU, 'Environment', 'Path', $1000FFFF,
    ValueType, 0, DataSize) = 0) and ((ValueType = 1) or (ValueType = 2));
  if Result then Result := RegQueryStringValue(HKCU, 'Environment', 'Path', Value);
end;

function WriteUserPath(Value: String; ValueType: Cardinal): Boolean;
begin
  if ValueType = 1 then Result := RegWriteStringValue(HKCU, 'Environment', 'Path', Value)
  else Result := RegWriteExpandStringValue(HKCU, 'Environment', 'Path', Value);
end;

function PreviousInstallDirectory: String;
var UninstallKey: String;
begin
  if not RegQueryStringValue(HKCU, LocationRegistryKey, 'InstallDir', Result) then
    Result := GetPreviousData('InstallDir', '');
  // Inno Setup also remembers the path for installations predating this location record.
  UninstallKey := 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#AppIdValue}_is1';
  StringChangeEx(UninstallKey, '{{', '{', True);
  if (Result = '') and RegKeyExists(HKCU, UninstallKey) then
    RegQueryStringValue(HKCU, UninstallKey, 'Inno Setup: App Path', Result);
end;

function GetDefaultInstallDirectory(Param: String): String;
begin
  Result := PreviousInstallDirectory;
  if Result = '' then Result := ExpandConstant('{#DefaultInstallDirectory}');
end;

procedure SaveInstallLocationAndPath;
var PathValue, OriginalPath, Directory, PreviousDirectory: String;
    ValueType, PreviousOwned, Owned, PathValueCreated: Cardinal;
begin
  Directory := ExpandConstant('{app}');
  PreviousDirectory := PreviousInstallDirectory;
  PreviousOwned := 0;
  RegQueryDWordValue(HKCU, LocationRegistryKey, 'PathEntryOwned', PreviousOwned);
  PathValueCreated := 0;
  RegQueryDWordValue(HKCU, LocationRegistryKey, 'PathValueCreated', PathValueCreated);
  if not RegValueExists(HKCU, 'Environment', 'Path') then PathValueCreated := 1;
  if not ReadUserPath(PathValue, ValueType) then begin
    SuppressibleMsgBox('程序已安装，但无法读取用户 PATH。请检查用户环境变量权限。', mbError, MB_OK, IDOK);
    exit;
  end;
  OriginalPath := PathValue;
  if (PreviousDirectory <> '') and (NormalizeDirectory(PreviousDirectory) <> NormalizeDirectory(Directory)) and (PreviousOwned = 1) then
    PathValue := PathWithoutDirectory(PathValue, PreviousDirectory);
  Owned := 0;
  if (NormalizeDirectory(PreviousDirectory) = NormalizeDirectory(Directory)) and (PreviousOwned = 1) then Owned := 1;
  if not PathContainsDirectory(PathValue, Directory) then begin
    if PathValue <> '' then PathValue := PathValue + ';';
    PathValue := PathValue + Directory;
    Owned := 1;
  end;
  if (PathValue <> OriginalPath) and not WriteUserPath(PathValue, ValueType) then begin
    SuppressibleMsgBox('程序已安装，但无法更新用户 PATH。请检查用户环境变量权限。', mbError, MB_OK, IDOK);
    exit;
  end;
  if not RegWriteStringValue(HKCU, LocationRegistryKey, 'InstallDir', Directory) or
    not RegWriteDWordValue(HKCU, LocationRegistryKey, 'PathEntryOwned', Owned) or
    not RegWriteDWordValue(HKCU, LocationRegistryKey, 'PathValueCreated', PathValueCreated) then
    RaiseException('无法保存安装位置记录。');
  Log('Installation directory recorded and user PATH updated: ' + Directory);
end;

procedure RegisterPreviousData(PreviousDataKey: Integer);
begin
  SetPreviousData(PreviousDataKey, 'InstallDir', ExpandConstant('{app}'));
end;

procedure RemoveInstallLocationAndPath;
var Directory, RecordedDirectory, PathValue, UpdatedPath: String;
    ValueType, Owned, PathValueCreated: Cardinal;
begin
  Directory := ExpandConstant('{app}');
  if not RegQueryStringValue(HKCU, LocationRegistryKey, 'InstallDir', RecordedDirectory) then exit;
  if NormalizeDirectory(RecordedDirectory) <> NormalizeDirectory(Directory) then exit;
  Owned := 0;
  RegQueryDWordValue(HKCU, LocationRegistryKey, 'PathEntryOwned', Owned);
  PathValueCreated := 0;
  RegQueryDWordValue(HKCU, LocationRegistryKey, 'PathValueCreated', PathValueCreated);
  if Owned = 1 then begin
    if not ReadUserPath(PathValue, ValueType) then RaiseException('无法读取用户 PATH，请检查用户环境变量权限。');
    UpdatedPath := PathWithoutDirectory(PathValue, Directory);
    if (UpdatedPath = '') and (PathValueCreated = 1) then RegDeleteValue(HKCU, 'Environment', 'Path')
    else if (UpdatedPath <> PathValue) and not WriteUserPath(UpdatedPath, ValueType) then
        RaiseException('无法清理用户 PATH，请检查用户环境变量权限。');
  end;
  RegDeleteValue(HKCU, LocationRegistryKey, 'PathValueCreated');
  RegDeleteValue(HKCU, LocationRegistryKey, 'PathEntryOwned');
  RegDeleteValue(HKCU, LocationRegistryKey, 'InstallDir');
  RegDeleteKeyIfEmpty(HKCU, LocationRegistryKey);
end;
