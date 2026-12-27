//! Cross-platform local and remote filesystem handler for STORM CONNECT File Manager.

use std::fs;
use std::path::Path;

use chrono::{DateTime, Utc};
use storm_connect_protocol::{
    compute_parent_remote_path, FileListResponsePayload, FileOpKind, FileOperationRequestPayload,
    FileOperationResponsePayload, RemoteFileEntry,
};

pub fn list_directory(path_str: &str) -> FileListResponsePayload {
    let trimmed = path_str.trim();
    if trimmed.is_empty() {
        return list_roots();
    }

    let path = Path::new(trimmed);
    let read_dir = match fs::read_dir(path) {
        Ok(rd) => rd,
        Err(e) => {
            return FileListResponsePayload {
                current_path: trimmed.to_string(),
                parent_path: compute_parent_remote_path(trimmed),
                entries: Vec::new(),
                error: Some(format!("Cannot list directory: {e}")),
            };
        }
    };

    let mut entries = Vec::new();
    for item in read_dir.flatten() {
        let name = item.file_name().to_string_lossy().to_string();
        let full = item.path().to_string_lossy().to_string();
        let meta = item.metadata().ok();
        let is_dir = meta.as_ref().map(|m| m.is_dir()).unwrap_or(false);
        let size = if is_dir {
            0
        } else {
            meta.as_ref().map(|m| m.len() as i64).unwrap_or(0)
        };
        let modified = meta
            .and_then(|m| m.modified().ok())
            .map(|t| DateTime::<Utc>::from(t).to_rfc3339())
            .unwrap_or_default();

        entries.push(RemoteFileEntry {
            name,
            full_path: full,
            is_directory: is_dir,
            size_bytes: size,
            last_modified_utc: modified,
        });
    }

    entries.sort_by(|a, b| {
        b.is_directory
            .cmp(&a.is_directory)
            .then_with(|| a.name.to_lowercase().cmp(&b.name.to_lowercase()))
    });

    FileListResponsePayload {
        current_path: trimmed.to_string(),
        parent_path: compute_parent_remote_path(trimmed),
        entries,
        error: None,
    }
}

fn list_roots() -> FileListResponsePayload {
    let mut entries = Vec::new();
    #[cfg(target_os = "windows")]
    {
        for letter in b'A'..=b'Z' {
            let root = format!("{}:\\", letter as char);
            if Path::new(&root).exists() {
                entries.push(RemoteFileEntry {
                    name: root.clone(),
                    full_path: root,
                    is_directory: true,
                    size_bytes: 0,
                    last_modified_utc: String::new(),
                });
            }
        }
    }
    #[cfg(not(target_os = "windows"))]
    {
        for candidate in ["/storage/emulated/0", "/", "/sdcard", "/tmp"] {
            if Path::new(candidate).exists() {
                entries.push(RemoteFileEntry {
                    name: candidate.to_string(),
                    full_path: candidate.to_string(),
                    is_directory: true,
                    size_bytes: 0,
                    last_modified_utc: String::new(),
                });
            }
        }
    }

    FileListResponsePayload {
        current_path: String::new(),
        parent_path: String::new(),
        entries,
        error: None,
    }
}

pub fn execute_file_operation(req: &FileOperationRequestPayload) -> FileOperationResponsePayload {
    let Some(kind) = FileOpKind::from_u8(req.kind) else {
        return FileOperationResponsePayload {
            success: false,
            message: format!("Unknown FileOpKind: {}", req.kind),
        };
    };
    let path = req.path.trim();
    if path.is_empty() {
        return FileOperationResponsePayload {
            success: false,
            message: "Empty path".to_string(),
        };
    }

    match kind {
        FileOpKind::CreateDirectory => match fs::create_dir_all(path) {
            Ok(_) => FileOperationResponsePayload {
                success: true,
                message: "Directory created".to_string(),
            },
            Err(e) => FileOperationResponsePayload {
                success: false,
                message: format!("Create directory failed: {e}"),
            },
        },
        FileOpKind::DeletePath => {
            let p = Path::new(path);
            let res = if p.is_dir() {
                fs::remove_dir_all(p)
            } else {
                fs::remove_file(p)
            };
            match res {
                Ok(_) => FileOperationResponsePayload {
                    success: true,
                    message: "Deleted".to_string(),
                },
                Err(e) => FileOperationResponsePayload {
                    success: false,
                    message: format!("Delete failed: {e}"),
                },
            }
        }
        FileOpKind::RenamePath => {
            let target = req.target_path.as_deref().unwrap_or("").trim();
            if target.is_empty() {
                return FileOperationResponsePayload {
                    success: false,
                    message: "Missing target path".to_string(),
                };
            }
            match fs::rename(path, target) {
                Ok(_) => FileOperationResponsePayload {
                    success: true,
                    message: "Renamed".to_string(),
                },
                Err(e) => FileOperationResponsePayload {
                    success: false,
                    message: format!("Rename failed: {e}"),
                },
            }
        }
    }
}
