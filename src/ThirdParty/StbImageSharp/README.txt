StbImageSharp - C# port of Sean Barrett's stb_image (https://github.com/StbSharp/StbImageSharp)
License: Public Domain or MIT (see the project's README). Vendored unchanged from commit 274a325dafc7dd1ddb715c36b32a23fd18b2d9ab Sun Nov 1 05:26:44 2026 +0700.
LAST BELL uses it to decode the JPEG textures of assets/env/ on every platform: raylib's own image loader is
built without JPEG support (both the prebuilt desktop library and the Android build).
