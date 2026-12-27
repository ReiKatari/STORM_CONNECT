# STORM CONNECT 2.0.0 Pure-Rust JNI ProGuard / R8 Rules
-keep class com.storm.connect.RustCore { *; }
-keepclassmembers class com.storm.connect.MainActivity$AndroidBridge { *; }
-keepattributes *Annotation*,Signature,InnerClasses,EnclosingMethod
