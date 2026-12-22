#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/../.."
mkdir -p .tools artifacts/ios-unsigned
xcodebuild -project samples/Fixture/QueenBeeFixture.xcodeproj -scheme QueenBeeFixture -configuration Release -destination generic/platform=iOS -derivedDataPath .tools/fixture CODE_SIGNING_ALLOWED=NO build
xcodebuild -project tools/ios/node_modules/appium-xcuitest-driver/node_modules/appium-webdriveragent/WebDriverAgent.xcodeproj -scheme WebDriverAgentRunner -configuration Release -destination generic/platform=iOS -derivedDataPath .tools/wda CODE_SIGNING_ALLOWED=NO build-for-testing
for product in fixture/Build/Products/Release-iphoneos/QueenBeeFixture.app wda/Build/Products/Release-iphoneos/WebDriverAgentRunner-Runner.app; do
  ditto -c -k --keepParent ".tools/$product" "artifacts/ios-unsigned/$(basename "$product").zip"
done
shasum -a 256 artifacts/ios-unsigned/*.zip
