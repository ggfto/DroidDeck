cmake_minimum_required(VERSION 3.20)
project(DroidDeckNativeCamera LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

if(MSVC)
    # Linka CRT estático (/MT) para as DLLs rodarem sem exigir redistributable do Visual C++
    set(CMAKE_MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
    add_compile_options(/W3 /EHsc /O2)
endif()

# 1. DirectShow Virtual Camera (Windows 10 e 11)
add_library(DroidDeckCam SHARED
    DroidDeckCam/DroidDeckCam.cpp
    DroidDeckCam/DroidDeckCam.def
)
target_include_directories(DroidDeckCam PRIVATE common)
target_link_libraries(DroidDeckCam PRIVATE strmiids ole32 oleaut32 shell32 advapi32 uuid)

# 2. Media Foundation Virtual Camera (Windows 11 22H2+ via MFCreateVirtualCamera)
add_library(DroidDeckMfCam SHARED
    DroidDeckMfCam/DroidDeckMfCam.cpp
    DroidDeckMfCam/DroidDeckMfCam.def
)
target_include_directories(DroidDeckMfCam PRIVATE common)
target_link_libraries(DroidDeckMfCam PRIVATE mfplat mfuuid ole32 oleaut32 shell32 advapi32 uuid)
