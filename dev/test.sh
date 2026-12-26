#!/bin/sh
cd "$(dirname "$0")/.."; mkdir -p /tmp/bt; REF=/usr/lib/mono/4.5
dotnet $(find /usr/lib/dotnet/sdk -name csc.dll | head -1) -nologo -noconfig -nostdlib -langversion:7.3 -out:/tmp/bt/dev.exe -r:$REF/mscorlib.dll -r:$REF/System.dll -r:$REF/System.Core.dll -r:$REF/System.Web.Extensions.dll src/Catalog.cs src/Engine.cs src/Sys.cs src/Bridge.cs dev/DevServer.cs || exit 1
rm -rf /tmp/bt/fs; mkdir -p /tmp/bt/fs; mono /tmp/bt/dev.exe "${1:-test}" /tmp/bt/fs $2
