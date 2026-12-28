fn main() {
    println!("cargo:rerun-if-changed=src/wddm.cpp");
    println!("cargo:rustc-link-lib=gdi32");
    cc::Build::new()
        .cpp(true)
        .file("src/wddm.cpp")
        .compile("wddm");
    slint_build::compile("ui/app.slint").unwrap();
    let mut res = winresource::WindowsResource::new();
    res.set_icon("legacy/resources/dashboard.ico")
        .set("ProductName", "Màn hình phụ Native")
        .set("CompanyName", "Minh Tâm Đoàn")
        .set("FileDescription", "Màn hình phụ · Rust + Slint");
    res.compile().unwrap();
}
