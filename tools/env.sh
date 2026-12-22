# Source from the project root.
if [ -x "$PWD/.tools/dotnet/dotnet" ]; then
  export DOTNET_ROOT="$PWD/.tools/dotnet"
  export PATH="$DOTNET_ROOT:$PATH"
fi
export PATH="$PWD/.tools/node_modules/.bin:$PATH"
export QB_IOS="$PWD/tools/ios"
