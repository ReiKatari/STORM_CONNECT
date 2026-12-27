package com.storm.connect

object RustCore {
    init {
        System.loadLibrary("storm_connect_core")
    }

    external fun startServer(dataDir: String, osLang: String): String
    external fun onFilesPicked(pathsJson: String, mode: String)
    external fun onFolderPicked(path: String, target: String)
    external fun getActiveSessionCount(): Int
    external fun getActiveSessionLabel(): String
}
