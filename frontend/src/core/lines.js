/**
 * Line counter of total code
 */
import fs from "fs";
import path from "path";

const countLines = (directories, specificFiles = [], extensions = [".js", ".ts", ".tsx", ".css"]) => {
    let totalLines = 0;

    const processFile = (filePath) => {
        const content = fs.readFileSync(filePath, "utf-8");
        return content.split("\n").filter((line) => line.trim() !== "").length;
    };

    const traverse = (dir) => {
        const items = fs.readdirSync(dir);

        items.forEach((item) => {
            const fullPath = path.join(dir, item);
            const stat = fs.statSync(fullPath);

            if (stat.isDirectory()) {
                traverse(fullPath); // Recurse into subdirectories
            } else if (extensions.includes(path.extname(item))) {
                totalLines += processFile(fullPath);
            }
        });
    };

    // Process each directory
    directories.forEach((directory) => {
        traverse(directory);
    });

    // Process specific files
    specificFiles.forEach((file) => {
        if (fs.existsSync(file) && extensions.includes(path.extname(file))) {
            totalLines += processFile(file);
        }
    });

    return totalLines;
};

// Source folders
const srcPaths = [
    path.join(process.cwd(), "src"),
    path.join(process.cwd(), "tests"),
];
// Specific files
const specificFiles = [path.join(process.cwd(), "index.html")];
// File types
const fileExtensions = [".js", ".ts", ".tsx", ".css", ".html"];
const total = countLines(srcPaths, specificFiles, fileExtensions);

console.log(`📁 Source folders: ${srcPaths.join(", ")}`);
console.log(`📄 Specific files: ${specificFiles.join(", ")}`);
console.log(`🔍 File types included: ${fileExtensions.join(", ")}`);
console.log(`📝 Total lines of code: ---{ ${total} }---`);
