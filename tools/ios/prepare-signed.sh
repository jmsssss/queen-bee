#!/bin/bash
# Operator-run on the provisioning Mac. No Xcode account updates or device registration.
set -euo pipefail
cd "$(dirname "$0")/../.."
: "${QB_TEAM:?Set the Apple development team ID}"
: "${QB_WDA_ID:?Set the provisioned runner ID without .xctrunner}"
: "${QB_SIGNER:?Set the matching Apple Development identity hash}"
[[ "$QB_TEAM" =~ ^[A-Z0-9]{10}$ && "$QB_WDA_ID" =~ ^[a-zA-Z0-9.-]+$ && "$QB_WDA_ID" != *.xctrunner ]] || exit 2
mkdir -p .tools
root="$(mktemp -d "$PWD/.tools/ios-signing.XXXXXXXX")"
wda="tools/ios/node_modules/appium-xcuitest-driver/node_modules/appium-webdriveragent"
ditto "$wda" "$root/wda"
sed -i '' "s/PRODUCT_BUNDLE_IDENTIFIER = com.facebook.WebDriverAgentRunner;/PRODUCT_BUNDLE_IDENTIFIER = $QB_WDA_ID;/g" "$root/wda/WebDriverAgent.xcodeproj/project.pbxproj"
common=(-configuration Release -destination generic/platform=iOS "DEVELOPMENT_TEAM=$QB_TEAM" CODE_SIGN_STYLE=Automatic)
xcodebuild -project samples/Fixture/QueenBeeFixture.xcodeproj -scheme QueenBeeFixture -derivedDataPath "$root/fix" "${common[@]}" build
xcodebuild -project "$root/wda/WebDriverAgent.xcodeproj" -scheme WebDriverAgentRunner -derivedDataPath "$root/build" "${common[@]}" build-for-testing
runner="$root/WebDriverAgentRunner-Runner.app"
fixture="$root/QueenBeeFixture.app"
ditto "$root/build/Build/Products/Release-iphoneos/WebDriverAgentRunner-Runner.app" "$runner"
ditto "$root/fix/Build/Products/Release-iphoneos/QueenBeeFixture.app" "$fixture"
test "$(plutil -extract CFBundleIdentifier raw "$runner/Info.plist")" = "$QB_WDA_ID.xctrunner"
mkdir "$root/excluded"
for lib in "$runner"/Frameworks/XC*; do
  if [ -e "$lib" ]; then mv "$lib" "$root/excluded/"; fi
done
codesign --force --sign "$QB_SIGNER" --preserve-metadata=identifier,entitlements,flags "$runner"
for app in "$runner" "$fixture"; do
  codesign --verify --deep --strict "$app"
  security cms -D -i "$app/embedded.mobileprovision" | plutil -extract ExpirationDate raw -
  ditto -c -k --keepParent "$app" "$app.zip"
  shasum -a 256 "$app.zip"
done
echo "Signed development apps: $root"
