cmake_minimum_required(VERSION 3.25)

if(NOT IS_DIRECTORY "${AEGINEXT_FFMPEG_ROOT}/bin" OR NOT AEGINEXT_NATIVE_OUTPUT_DIR)
    message(FATAL_ERROR "A selected FFmpeg SDK and Debug output directory are required.")
endif()

foreach(tool IN ITEMS ffmpeg ffprobe)
    if(NOT EXISTS "${AEGINEXT_FFMPEG_ROOT}/bin/${tool}" OR IS_DIRECTORY "${AEGINEXT_FFMPEG_ROOT}/bin/${tool}")
        message(FATAL_ERROR "The selected FFmpeg SDK has no bin/${tool} executable.")
    endif()
endforeach()

# A symlink lets dyld resolve @loader_path relative to the original SDK executable.
file(MAKE_DIRECTORY "${AEGINEXT_NATIVE_OUTPUT_DIR}/tools")
foreach(tool IN ITEMS ffmpeg ffprobe)
    file(CREATE_LINK "${AEGINEXT_FFMPEG_ROOT}/bin/${tool}" "${AEGINEXT_NATIVE_OUTPUT_DIR}/tools/${tool}" SYMBOLIC)
endforeach()
