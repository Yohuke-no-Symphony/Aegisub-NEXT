!include "WinCore.nsh"
!include "StrFunc.nsh"
${Using:StrFunc} StrRep

!define USER_ENVIRONMENT_KEY "Environment"
!define MACHINE_ENVIRONMENT_KEY "SYSTEM\CurrentControlSet\Control\Session Manager\Environment"
!define PATH_BUFFER_BYTES 65534
!define PATH_VALUE_FLAGS 0x10000006 ; RRF_NOEXPAND | RRF_RT_REG_SZ | RRF_RT_REG_EXPAND_SZ
!define PATH_KEY_ACCESS 0x103 ; KEY_WOW64_64KEY | KEY_QUERY_VALUE | KEY_SET_VALUE

Var pathOwnership

; Keep the raw UTF-16 value outside NSIS strings. Only copy one bounded segment
; at a time for comparison, leaving every other byte (including %VAR%) intact.
!macro AegiNextEnvironmentPath PREFIX
Function ${PREFIX}UpdateEnvironmentPath
    ${If} $MultiUser.InstallMode == "AllUsers"
        StrCpy $0 ${HKEY_LOCAL_MACHINE}
        StrCpy $1 "${MACHINE_ENVIRONMENT_KEY}"
    ${Else}
        StrCpy $0 ${HKEY_CURRENT_USER}
        StrCpy $1 "${USER_ENVIRONMENT_KEY}"
    ${EndIf}
    !if "${PREFIX}" == ""
        System::Call 'advapi32::RegCreateKeyExW(p r0, w r1, i 0, p 0, i 0, i ${PATH_KEY_ACCESS}, p 0, *p .r0, p 0) i .r8'
    !else
        System::Call 'advapi32::RegOpenKeyExW(p r0, w r1, i 0, i ${PATH_KEY_ACCESS}, *p .r0) i .r8'
        StrCmp $8 ${ERROR_FILE_NOT_FOUND} path_unchanged
    !endif
    StrCmp $8 ${ERROR_SUCCESS} 0 path_failed
    System::Alloc ${PATH_BUFFER_BYTES}
    Pop $1
    StrCmp $1 0 path_close_failed

    ; $0 key, $1 buffer, $2 registry type, $3 byte count including the terminator.
    System::Call 'advapi32::RegGetValueW(p r0, p 0, w "Path", i ${PATH_VALUE_FLAGS}, *i .r2, p r1, *i ${PATH_BUFFER_BYTES} .r3) i .r8'
    ${If} $8 == ${ERROR_FILE_NOT_FOUND}
        !if "${PREFIX}" == ""
            StrCpy $pathOwnership "Created"
            StrCpy $2 ${REG_EXPAND_SZ}
            StrCpy $3 2
            System::Call '*$1(&i2 0)'
        !else
            Goto path_done
        !endif
    ${ElseIf} $8 == ${ERROR_SUCCESS}
        System::Call 'kernel32::lstrlenW(p r1) i .r6'
        IntOp $6 $6 + 1
        IntOp $6 $6 * 2
        StrCmp $3 $6 0 path_free_failed
        !if "${PREFIX}" == ""
            StrCpy $pathOwnership "Appended"
        !endif
    ${Else}
        Goto path_free_failed
    ${EndIf}

    ; $4 starts the current segment, $5 points to its separator, $9 to the end.
    StrCpy $4 $1
    IntOp $9 $1 + $3
    IntOp $9 $9 - 2
    ${Do}
        System::Call 'shlwapi::StrChrW(p r4, i 59) p .r5'
        ${If} $5 == 0
            StrCpy $5 $9
        ${EndIf}
        IntOp $6 $5 - $4
        IntOp $6 $6 / 2
        ${If} $6 < ${NSIS_MAX_STRLEN}
            IntOp $6 $6 + 1
            System::Call 'kernel32::lstrcpynW(w .r7, p r4, i r6)'
            !if "${PREFIX}" == ""
                StrCpy $6 ' "$\t'
                System::Call 'shlwapi::StrTrimW(w r7.r7, w r6)'
                ${StrRep} $7 "$7" "/" "\"
                ${Do}
                    StrCpy $6 $7 1 -1
                    ${IfThen} $6 != "\" ${|} ${ExitDo} ${|}
                    StrCpy $7 $7 -1
                ${Loop}
                StrCmp $7 $INSTDIR path_done
            !else
                StrCmp $7 $INSTDIR path_remove
            !endif
        ${EndIf}
        ${IfThen} $5 == $9 ${|} ${ExitDo} ${|}
        IntOp $4 $5 + 2
    ${Loop}

    !if "${PREFIX}" == ""
        StrLen $6 $INSTDIR
        IntOp $6 $6 * 2
        ${If} $3 > 2
            IntOp $6 $6 + 2
        ${EndIf}
        IntOp $6 $6 + $3
        ${IfThen} $6 > ${PATH_BUFFER_BYTES} ${|} Goto path_free_failed ${|}
        ${If} $3 > 2
            System::Call '*$9(&i2 59)'
            IntOp $9 $9 + 2
        ${EndIf}
        StrCpy $7 $INSTDIR
        System::Call 'kernel32::lstrcpyW(p r9, w r7)'
        StrCpy $3 $6
        ClearErrors
        WriteINIStr "$INSTDIR\install-state.ini" "Install" "PathOwnership" "$pathOwnership"
        IfErrors path_free_failed
    !else
        Goto path_done
    path_remove:
        ${If} $5 != $9
            IntOp $5 $5 + 2
            IntOp $6 $9 - $5
            IntOp $6 $6 + 2
            System::Call 'kernel32::RtlMoveMemory(p r4, p r5, i r6)'
        ${Else}
            ${If} $4 != $1
                IntOp $4 $4 - 2
            ${ElseIf} $pathOwnership == "Created"
                System::Call 'advapi32::RegDeleteValueW(p r0, w "Path") i .r8'
                Goto path_written
            ${EndIf}
            System::Call '*$4(&i2 0)'
        ${EndIf}
        System::Call 'kernel32::lstrlenW(p r1) i .r3'
        IntOp $3 $3 + 1
        IntOp $3 $3 * 2
    !endif
    System::Call 'advapi32::RegSetValueExW(p r0, w "Path", i 0, i r2, p r1, i r3) i .r8'
    !if "${PREFIX}" == ""
        ${If} $8 != ${ERROR_SUCCESS}
            DeleteINIStr "$INSTDIR\install-state.ini" "Install" "PathOwnership"
        ${EndIf}
    !else
    path_written:
    !endif
    StrCmp $8 ${ERROR_SUCCESS} 0 path_free_failed
    SendMessage ${HWND_BROADCAST} ${WM_SETTINGCHANGE} 0 "STR:Environment" /TIMEOUT=5000
path_done:
    System::Free $1
    System::Call 'advapi32::RegCloseKey(p r0)'
    !if "${PREFIX}" != ""
    path_unchanged:
    !endif
    ClearErrors
    Return
path_free_failed:
    System::Free $1
path_close_failed:
    System::Call 'advapi32::RegCloseKey(p r0)'
path_failed:
    MessageBox MB_OK|MB_ICONSTOP "$(PathFailed)" /SD IDOK
    SetErrorLevel 1
    Abort
FunctionEnd
!macroend

!insertmacro AegiNextEnvironmentPath ""
!insertmacro AegiNextEnvironmentPath "un."
